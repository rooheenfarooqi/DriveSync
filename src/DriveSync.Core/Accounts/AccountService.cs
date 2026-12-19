namespace DriveSync.Core.Accounts;

/// <summary>What a sign-in attempt did.</summary>
public enum SignInOutcome { Ok, NoMatch, Disabled }

/// <summary>The result of a sign-in or sign-up attempt.</summary>
public sealed record SignInResult(SignInOutcome Outcome, UserRecord? User);

/// <summary>
/// Accounts, roles and permissions for the whole app.
///
/// Everything the management screens read or change goes through here, and every one of those calls
/// checks the signed-in account's permissions first (<see cref="Require"/>), so hiding a screen is
/// never the only thing standing in the way. The design's rules live here too: at least one active
/// admin, "manage people" implies "view people", and a designation's access level decides whether a
/// User is really a Manager.
///
/// The data is cached in memory and refreshed from <see cref="AccountStore"/> on change, so the UI
/// never waits on SQLite; the first load happens on a background thread at start-up.
/// </summary>
public sealed class AccountService
{
    private readonly AccountStore _store;
    private readonly SessionStore _sessions;
    private readonly object _gate = new();

    private List<UserRecord> _users = new();
    private List<DesignationRecord> _designations = new();
    private Dictionary<string, bool> _managerPermissions = Permissions.ManagerDefaults();
    private SignupRules _signup = new();
    private SearchPageConfig _page = new();
    private UserRecord? _current;

    public AccountService(string databasePath)
    {
        _store = new AccountStore(databasePath);
        _sessions = new SessionStore(_store);
    }

    public AccountStore Store => _store;

    /// <summary>The signed-in account, or null when the sign-in screen is showing.</summary>
    public UserRecord? Current { get { lock (_gate) return _current; } }

    /// <summary>True while an admin or manager is looking at the user search page as a user would see it.</summary>
    public bool PreviewingUserPage { get; private set; }

    public IReadOnlyList<UserRecord> Users { get { lock (_gate) return _users.Select(u => u.Clone()).ToList(); } }
    public IReadOnlyList<DesignationRecord> Designations { get { lock (_gate) return _designations.Select(d => d.Clone()).ToList(); } }
    public IReadOnlyDictionary<string, bool> ManagerPermissions { get { lock (_gate) return new Dictionary<string, bool>(_managerPermissions); } }
    public SignupRules Signup { get { lock (_gate) return _signup.Clone(); } }
    public SearchPageConfig SearchPage { get { lock (_gate) return _page.Clone(); } }

    /// <summary>Raised when the signed-in account changes (sign in, sign out, preview).</summary>
    public event Action? SessionChanged;

    /// <summary>Raised when what the signed-in account may see changes, so navigation re-applies at once.</summary>
    public event Action? AccessChanged;

    public event Action? UsersChanged;
    public event Action? DesignationsChanged;
    public event Action? SearchPageChanged;

    /// <summary>Raised when a person's shared folders change, so the index and results can follow.</summary>
    public event Action<UserRecord>? GrantsChanged;

    // ==================================================================
    // Loading
    // ==================================================================

    /// <summary>Creates the tables, seeds the defaults and reads everything in. Runs off the UI thread.</summary>
    public Task LoadAsync() => Task.Run(() =>
    {
        _store.EnsureSchema();
        SeedExampleAccounts();
        Reload();
    });

    private void Reload()
    {
        List<UserRecord> users = _store.LoadUsers();
        List<DesignationRecord> designations = _store.LoadDesignations();
        Dictionary<string, bool> perms = _store.LoadManagerPermissions();
        SignupRules signup = _store.LoadSignupRules();
        SearchPageConfig page = _store.LoadSearchPage();
        lock (_gate)
        {
            _users = users;
            _designations = designations;
            _managerPermissions = perms;
            _signup = signup;
            _page = page;
            if (_current != null) _current = _users.FirstOrDefault(u => u.Id == _current.Id);
        }
    }

    /// <summary>Signs in again from a "Keep me signed in" token, if there is one and the account still works.</summary>
    public UserRecord? RestoreSession()
    {
        int? id = _sessions.Restore();
        if (id == null) return null;
        UserRecord? u;
        lock (_gate) u = _users.FirstOrDefault(x => x.Id == id.Value);
        if (u == null || u.Status != UserStatus.Active)
        {
            _sessions.Forget();
            return null;
        }
        lock (_gate) _current = u;
        TouchActive(u);
        SessionChanged?.Invoke();
        AccessChanged?.Invoke();
        return u;
    }

    /// <summary>
    /// The prototype's example accounts, for comparing the app with design/drivesync-v2.html side by side.
    /// DEBUG builds only, and only when DRIVESYNC_DEMO_ACCOUNTS=1 is set, so no release ever ships an
    /// account with a password that is written down in the design, and a plain debug run starts empty
    /// with the first-admin bootstrap, exactly like a real installation.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private void SeedExampleAccounts()
    {
        if (Environment.GetEnvironmentVariable("DRIVESYNC_DEMO_ACCOUNTS") != "1") return;
        if (_store.LoadUsers().Count > 0) return;
        List<DesignationRecord> d = _store.LoadDesignations();
        int? Des(string name) => d.FirstOrDefault(x => x.Name == name)?.Id;
        (string Name, string Email, UserRole Role, string? Designation, UserStatus Status, FileAccessState Access)[] seed =
        {
            ("Sara Khan", "sara.khan@example.org", UserRole.Admin, null, UserStatus.Active, FileAccessState.Granted),
            ("Bilal Ahmed", "bilal.ahmed@example.org", UserRole.User, "Manager", UserStatus.Active, FileAccessState.Granted),
            ("Hina Tariq", "hina.tariq@example.org", UserRole.User, "Developer", UserStatus.Active, FileAccessState.Granted),
            ("Usman Ali", "usman.ali@example.org", UserRole.User, "HR", UserStatus.Active, FileAccessState.Skipped),
            ("Zara Malik", "zara.malik@example.org", UserRole.User, "Employee", UserStatus.Disabled, FileAccessState.Granted),
            ("Omar Shah", "omar.shah@example.org", UserRole.User, "General Staff", UserStatus.Active, FileAccessState.Denied),
        };
        foreach (var (name, email, role, designation, status, access) in seed)
        {
            var (hash, salt) = PasswordHasher.Create("demo1234");
            _store.InsertUser(new UserRecord
            {
                FullName = name, Email = email, Role = role,
                DesignationId = designation == null ? null : Des(designation),
                Status = status, FileAccess = access, FirstRunPending = false,
                PasswordHash = hash, PasswordSalt = salt,
                CreatedAt = DateTime.Now.AddDays(-30), LastActiveAt = DateTime.Now.AddHours(-3),
            });
        }
    }

    // ==================================================================
    // Access level and permissions
    // ==================================================================

    public AccessLevel LevelOf(UserRecord? user)
    {
        if (user == null) return AccessLevel.User;
        if (user.Role == UserRole.Admin) return AccessLevel.Admin;
        DesignationRecord? d = DesignationOf(user);
        return d?.AccessLevel == DesignationLevel.Manager ? AccessLevel.Manager : AccessLevel.User;
    }

    public AccessLevel CurrentLevel => LevelOf(Current);

    public DesignationRecord? DesignationOf(UserRecord? user)
    {
        if (user?.DesignationId == null) return null;
        lock (_gate) return _designations.FirstOrDefault(d => d.Id == user.DesignationId.Value)?.Clone();
    }

    /// <summary>"Admin" for an admin, otherwise the designation's name (the pill in the account menu and People).</summary>
    public string RoleLabel(UserRecord user) => user.Role == UserRole.Admin ? "Admin" : DesignationOf(user)?.Name ?? "User";

    /// <summary>True when this account has the permission. The single rule every check goes through.</summary>
    public bool Can(string permission, UserRecord? user)
    {
        if (user == null || user.Status != UserStatus.Active) return false;
        Permission? p = Permissions.Find(permission);
        if (p == null) return false;
        AccessLevel level = LevelOf(user);
        if (level == AccessLevel.Admin) return true;
        if (p.AlwaysOn) return true;
        if (level == AccessLevel.User || p.AdminOnly) return false;
        lock (_gate) return _managerPermissions.TryGetValue(permission, out bool on) && on;
    }

    public bool Can(string permission) => Can(permission, Current);

    /// <summary>Throws unless the signed-in account has the permission. Called by every management method.</summary>
    public void Require(string permission)
    {
        if (!Can(permission)) throw new PermissionDeniedException(permission);
    }

    // ==================================================================
    // Sign in, sign up, sign out
    // ==================================================================

    public SignInResult SignIn(string email, string password, bool rememberMe)
    {
        UserRecord? user = _store.FindByEmail(email.Trim());
        if (user == null || !PasswordHasher.Verify(password, user.PasswordHash, user.PasswordSalt))
            return new SignInResult(SignInOutcome.NoMatch, null);
        if (user.Status != UserStatus.Active)
            return new SignInResult(SignInOutcome.Disabled, null);

        Reload();
        lock (_gate) _current = _users.FirstOrDefault(u => u.Id == user.Id) ?? user;
        UserRecord signed = Current!;
        TouchActive(signed);
        if (rememberMe) _sessions.Remember(signed.Id);
        else _sessions.Forget();
        SessionChanged?.Invoke();
        AccessChanged?.Invoke();
        return new SignInResult(SignInOutcome.Ok, signed);
    }

    /// <summary>True when no admin account exists yet, so the first admin sign-up needs no code.</summary>
    public bool NeedsFirstAdmin
    {
        get { lock (_gate) return !_users.Any(u => u.Role == UserRole.Admin); }
    }

    /// <summary>Creates an account from the sign-up form and signs the person in. Validation happens first, in the page.</summary>
    public UserRecord SignUp(string fullName, string email, string password, UserRole role, int? designationId)
    {
        var (hash, salt) = PasswordHasher.Create(password);
        var user = new UserRecord
        {
            FullName = fullName.Trim(),
            Email = email.Trim(),
            Role = role,
            DesignationId = role == UserRole.User ? designationId : null,
            Status = UserStatus.Active,
            FileAccess = FileAccessState.Pending,
            FirstRunPending = true,
            PasswordHash = hash,
            PasswordSalt = salt,
            CreatedAt = DateTime.Now,
            LastActiveAt = DateTime.Now,
        };
        _store.InsertUser(user);
        Reload();
        lock (_gate) _current = _users.FirstOrDefault(u => u.Id == user.Id) ?? user;
        _sessions.Remember(user.Id);
        UsersChanged?.Invoke();
        SessionChanged?.Invoke();
        AccessChanged?.Invoke();
        return Current!;
    }

    public void SignOut()
    {
        _sessions.Forget();
        PreviewingUserPage = false;
        lock (_gate) _current = null;
        SessionChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    /// <summary>"Preview the user search page" from the account menu, and "Back to admin".</summary>
    public void SetPreviewUserPage(bool on)
    {
        if (on) Require(Permissions.Settings);
        PreviewingUserPage = on;
        SessionChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    private void TouchActive(UserRecord user)
    {
        DateTime now = DateTime.Now;
        user.LastActiveAt = now;
        Task.Run(() => _store.TouchLastActive(user.Id, now));
    }

    /// <summary>Marks the file-access flow as finished for this account.</summary>
    public void CompleteFileAccess(UserRecord user, FileAccessState state)
    {
        UserRecord? stored = _store.FindById(user.Id);
        if (stored == null) return;
        stored.FileAccess = state;
        stored.FirstRunPending = false;
        _store.UpdateUser(stored);
        Reload();
        UsersChanged?.Invoke();
        SessionChanged?.Invoke();
    }

    // ==================================================================
    // Shared folders
    // ==================================================================

    public IReadOnlyList<FolderGrant> GrantsOf(int userId) => _store.LoadGrants(userId);
    public IReadOnlyList<FolderGrant> AllGrants() => _store.LoadAllGrants();

    public void AddGrants(UserRecord user, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        _store.AddGrants(user.Id, paths);
        Reload();
        GrantsChanged?.Invoke(user);
    }

    public void RemoveGrant(UserRecord user, string path)
    {
        _store.RemoveGrant(user.Id, path);
        if (_store.LoadGrants(user.Id).Count == 0)
        {
            UserRecord? stored = _store.FindById(user.Id);
            if (stored != null && stored.FileAccess == FileAccessState.Granted)
            {
                stored.FileAccess = FileAccessState.Skipped;
                _store.UpdateUser(stored);
            }
        }
        Reload();
        GrantsChanged?.Invoke(user);
        SessionChanged?.Invoke();
    }

    // ==================================================================
    // Recent searches (the person's own, never anyone else's)
    // ==================================================================

    public IReadOnlyList<string> RecentSearches(int userId) =>
        SearchPage.ShowRecentSearches ? _store.LoadRecentSearches(userId) : Array.Empty<string>();

    public void RememberSearch(int userId, string query)
    {
        string q = query.Trim();
        if (q.Length == 0 || !SearchPage.ShowRecentSearches) return;
        Task.Run(() => _store.AddRecentSearch(userId, q));
    }

    // ==================================================================
    // People (users_view / users_manage)
    // ==================================================================

    public IReadOnlyList<UserRecord> ListPeople()
    {
        Require(Permissions.UsersView);
        return Users;
    }

    /// <summary>Active admins. Used by the "DriveSync needs at least one admin" rules.</summary>
    public int ActiveAdminCount
    {
        get { lock (_gate) return _users.Count(u => u.Role == UserRole.Admin && u.Status == UserStatus.Active); }
    }

    /// <summary>True when this account is the only active admin left, so it can't be demoted, turned off or deleted.</summary>
    public bool IsLastActiveAdmin(UserRecord user) =>
        user.Role == UserRole.Admin && user.Status == UserStatus.Active && ActiveAdminCount <= 1;

    public bool EmailInUse(string email, int? exceptUserId = null)
    {
        lock (_gate)
            return _users.Any(u => u.Email.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase) && u.Id != exceptUserId);
    }

    /// <summary>Creates an account from the Add person dialog, with its temporary password.</summary>
    public UserRecord AddPerson(string fullName, string email, UserRole role, int? designationId, string temporaryPassword)
    {
        Require(Permissions.UsersManage);
        var (hash, salt) = PasswordHasher.Create(temporaryPassword);
        var user = new UserRecord
        {
            FullName = fullName.Trim(),
            Email = email.Trim(),
            Role = role,
            DesignationId = role == UserRole.User ? designationId : null,
            Status = UserStatus.Active,
            FileAccess = FileAccessState.Pending,
            FirstRunPending = true,
            PasswordHash = hash,
            PasswordSalt = salt,
            CreatedAt = DateTime.Now,
            LastActiveAt = DateTime.Now,
        };
        _store.InsertUser(user);
        Reload();
        UsersChanged?.Invoke();
        AccessChanged?.Invoke();
        return user;
    }

    /// <summary>Saves the Edit person dialog. A new password is only set when the admin asked for one.</summary>
    public void UpdatePerson(int id, string fullName, string email, UserRole role, int? designationId, string? newPassword)
    {
        Require(Permissions.UsersManage);
        UserRecord? stored = _store.FindById(id);
        if (stored == null) return;
        if (stored.Role == UserRole.Admin && role != UserRole.Admin && IsLastActiveAdmin(stored))
            throw new InvalidOperationException("DriveSync needs at least one admin. Make someone else an admin first.");
        stored.FullName = fullName.Trim();
        stored.Email = email.Trim();
        stored.Role = role;
        stored.DesignationId = role == UserRole.User ? designationId : null;
        if (newPassword != null)
        {
            var (hash, salt) = PasswordHasher.Create(newPassword);
            stored.PasswordHash = hash;
            stored.PasswordSalt = salt;
        }
        _store.UpdateUser(stored);
        Reload();
        UsersChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    /// <summary>Turn off / Turn on. Returns the new status; throws for the last active admin.</summary>
    public UserStatus TogglePerson(int id)
    {
        Require(Permissions.UsersManage);
        UserRecord? stored = _store.FindById(id);
        if (stored == null) throw new InvalidOperationException("That account no longer exists.");
        if (stored.Status == UserStatus.Active && IsLastActiveAdmin(stored))
            throw new InvalidOperationException("Make someone else an admin first.");
        stored.Status = stored.Status == UserStatus.Active ? UserStatus.Disabled : UserStatus.Active;
        _store.UpdateUser(stored);
        Reload();
        UsersChanged?.Invoke();
        AccessChanged?.Invoke();
        return stored.Status;
    }

    /// <summary>Deletes an account. The caller keeps the record and its grants so Undo can put them back.</summary>
    public void DeletePerson(int id)
    {
        Require(Permissions.UsersManage);
        UserRecord? stored = _store.FindById(id);
        if (stored == null) return;
        if (stored.Role == UserRole.Admin && stored.Status == UserStatus.Active && ActiveAdminCount <= 1)
            throw new InvalidOperationException("Make someone else an admin first.");
        _store.DeleteUser(id);
        Reload();
        UsersChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    /// <summary>Undo of a delete: puts the account and the folders it had shared back.</summary>
    public UserRecord RestorePerson(UserRecord user, IReadOnlyList<FolderGrant> grants)
    {
        Require(Permissions.UsersManage);
        UserRecord copy = user.Clone();
        copy.Id = 0;
        _store.InsertUser(copy);
        if (grants.Count > 0) _store.AddGrants(copy.Id, grants.Select(g => g.FolderPath));
        Reload();
        UsersChanged?.Invoke();
        AccessChanged?.Invoke();
        return copy;
    }

    // ==================================================================
    // Designations
    // ==================================================================

    public int PeopleWithDesignation(int designationId)
    {
        lock (_gate) return _users.Count(u => u.Role == UserRole.User && u.DesignationId == designationId);
    }

    public DesignationRecord AddDesignation(string name, DesignationLevel level)
    {
        Require(Permissions.Designations);
        int order;
        lock (_gate) order = _designations.Count == 0 ? 0 : _designations.Max(d => d.SortOrder) + 1;
        var d = new DesignationRecord { Name = name.Trim(), AccessLevel = level, SortOrder = order, IsApproved = false };
        _store.InsertDesignation(d);
        Reload();
        DesignationsChanged?.Invoke();
        AccessChanged?.Invoke();
        return d;
    }

    public void RenameDesignation(int id, string name, bool approved)
    {
        Require(Permissions.Designations);
        DesignationRecord? d;
        lock (_gate) d = _designations.FirstOrDefault(x => x.Id == id)?.Clone();
        if (d == null) return;
        d.Name = name.Trim();
        d.IsApproved = approved;
        _store.UpdateDesignation(d);
        Reload();
        DesignationsChanged?.Invoke();
        UsersChanged?.Invoke();
    }

    /// <summary>Changing an access level takes effect immediately for anyone signed in.</summary>
    public void SetDesignationLevel(int id, DesignationLevel level)
    {
        Require(Permissions.Designations);
        DesignationRecord? d;
        lock (_gate) d = _designations.FirstOrDefault(x => x.Id == id)?.Clone();
        if (d == null) return;
        d.AccessLevel = level;
        _store.UpdateDesignation(d);
        Reload();
        DesignationsChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    public void MoveDesignationUp(int id)
    {
        Require(Permissions.Designations);
        List<DesignationRecord> list;
        lock (_gate) list = _designations.Select(d => d.Clone()).ToList();
        int i = list.FindIndex(d => d.Id == id);
        if (i <= 0) return;
        (list[i - 1], list[i]) = (list[i], list[i - 1]);
        _store.ReplaceDesignations(list);
        Reload();
        DesignationsChanged?.Invoke();
    }

    public void DeleteDesignation(int id)
    {
        Require(Permissions.Designations);
        if (PeopleWithDesignation(id) > 0) throw new InvalidOperationException("Someone still uses this designation.");
        lock (_gate)
            if (_designations.Count <= 1) throw new InvalidOperationException("Users need one to choose from when they sign up.");
        _store.DeleteDesignation(id);
        Reload();
        DesignationsChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    /// <summary>Undo of a delete: puts the designation back where it was.</summary>
    public void RestoreDesignation(DesignationRecord d, int position)
    {
        Require(Permissions.Designations);
        List<DesignationRecord> list;
        lock (_gate) list = _designations.Select(x => x.Clone()).ToList();
        DesignationRecord copy = d.Clone();
        copy.Id = 0;
        list.Insert(Math.Clamp(position, 0, list.Count), copy);
        _store.ReplaceDesignations(list);
        Reload();
        DesignationsChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    /// <summary>What a Replace list would do, worked out before anything is written.</summary>
    public sealed record ReplacePlan(IReadOnlyList<DesignationRecord> Result, IReadOnlyList<DesignationRecord> Kept);

    /// <summary>
    /// Replace list: one designation per line, a trailing * meaning manager access. Names that already
    /// exist keep their id (so nobody loses their designation), everything listed becomes approved, and
    /// designations people are still using are kept at the end.
    /// </summary>
    public ReplacePlan PlanReplaceDesignations(string text)
    {
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || !seen.Add(line)) continue;
            lines.Add(line);
        }

        List<DesignationRecord> existing;
        lock (_gate) existing = _designations.Select(d => d.Clone()).ToList();

        var next = new List<DesignationRecord>();
        foreach (string line in lines)
        {
            bool manager = line.TrimEnd().EndsWith('*');
            string name = (manager ? line.TrimEnd().TrimEnd('*') : line).Trim();
            if (name.Length == 0) continue;
            DesignationRecord? old = existing.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            next.Add(new DesignationRecord
            {
                Id = old?.Id ?? 0,
                Name = name,
                AccessLevel = manager ? DesignationLevel.Manager : DesignationLevel.User,
                IsApproved = true,
            });
        }

        var kept = existing
            .Where(d => !next.Any(n => n.Id == d.Id) && PeopleWithDesignation(d.Id) > 0)
            .Select(d => d.Clone())
            .ToList();

        return new ReplacePlan(next.Concat(kept).ToList(), kept);
    }

    public void ApplyReplaceDesignations(ReplacePlan plan)
    {
        Require(Permissions.Designations);
        _store.ReplaceDesignations(plan.Result);
        Reload();
        DesignationsChanged?.Invoke();
        AccessChanged?.Invoke();
    }

    // ==================================================================
    // Access & roles
    // ==================================================================

    /// <summary>
    /// Switches one manager permission. Turning on "Add, edit and disable people" also turns on
    /// "View people"; turning off "View people" also turns off "Add, edit and disable people".
    /// </summary>
    public bool SetManagerPermission(string key, bool enabled)
    {
        Require(Permissions.Access);
        Permission? p = Permissions.Find(key);
        if (p == null || p.AlwaysOn || p.AdminOnly) return false;
        lock (_gate)
        {
            _managerPermissions[key] = enabled;
            if (key == Permissions.UsersManage && enabled) _managerPermissions[Permissions.UsersView] = true;
            if (key == Permissions.UsersView && !enabled) _managerPermissions[Permissions.UsersManage] = false;
        }
        Dictionary<string, bool> snapshot;
        lock (_gate) snapshot = new Dictionary<string, bool>(_managerPermissions);
        foreach (var (k, v) in snapshot) _store.SaveManagerPermission(k, v);
        AccessChanged?.Invoke();
        return enabled;
    }

    public void SetRequireAdminCode(bool required)
    {
        Require(Permissions.Access);
        SignupRules rules = Signup;
        rules.RequireAdminCode = required;
        if (string.IsNullOrWhiteSpace(rules.AdminCode)) rules.AdminCode = PasswordHasher.NewAdminCode();
        _store.SaveSignupRules(rules);
        lock (_gate) _signup = rules;
        AccessChanged?.Invoke();
    }

    public void SetAskForFileAccess(bool ask)
    {
        Require(Permissions.Access);
        SignupRules rules = Signup;
        rules.AskForFileAccess = ask;
        _store.SaveSignupRules(rules);
        lock (_gate) _signup = rules;
        AccessChanged?.Invoke();
    }

    /// <summary>"New code" — the old code stops working at once.</summary>
    public string NewAdminCode()
    {
        Require(Permissions.Access);
        SignupRules rules = Signup;
        rules.AdminCode = PasswordHasher.NewAdminCode();
        _store.SaveSignupRules(rules);
        lock (_gate) _signup = rules;
        AccessChanged?.Invoke();
        return rules.AdminCode;
    }

    // ==================================================================
    // Settings → User search page
    // ==================================================================

    public void SaveSearchPage(SearchPageConfig config)
    {
        Require(Permissions.Settings);
        SearchPageConfig copy = config.Clone();
        _store.SaveSearchPage(copy);
        lock (_gate) _page = copy;
        SearchPageChanged?.Invoke();
    }

    /// <summary>Changes one field of the user search page and saves at once (the live preview uses this).</summary>
    public void UpdateSearchPage(Action<SearchPageConfig> change)
    {
        Require(Permissions.Settings);
        SearchPageConfig copy = SearchPage;
        change(copy);
        _store.SaveSearchPage(copy);
        lock (_gate) _page = copy;
        SearchPageChanged?.Invoke();
    }
}
