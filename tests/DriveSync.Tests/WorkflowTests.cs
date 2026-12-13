using DriveSync.Core.Accounts;
using Xunit;

namespace DriveSync.Tests;

/// <summary>
/// The workflows end to end, through the service rather than the screens: the admin code, the sign-up
/// rules, the search-page settings, recent searches and the remembered session. These check that a
/// feature really works, not just that its controls exist.
/// </summary>
public class WorkflowTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly AccountService _service;

    public WorkflowTests() => _service = _db.NewService();

    public void Dispose() => _db.Dispose();

    private UserRecord Admin() => _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);

    // ---- the admin code ----

    [Fact]
    public void An_admin_code_is_generated_and_required_once_an_admin_exists()
    {
        Assert.True(_service.Signup.RequireAdminCode);
        Assert.Matches("^DS-[A-Z0-9]{4}-[0-9]{4}$", _service.Signup.AdminCode);
        // Before the first admin the sign-up form skips the code; afterwards it asks for one.
        Assert.True(_service.NeedsFirstAdmin);
        Admin();
        Assert.False(_service.NeedsFirstAdmin);
    }

    [Fact]
    public void A_new_admin_code_stops_the_old_one_working()
    {
        Admin();
        string before = _service.Signup.AdminCode;
        string after = _service.NewAdminCode();
        Assert.NotEqual(before, after);
        Assert.Equal(after, _service.Signup.AdminCode);
        Assert.False(AccountRules.AdminCodeMatches(before, _service.Signup.AdminCode));
        Assert.True(AccountRules.AdminCodeMatches(after.ToLowerInvariant(), _service.Signup.AdminCode));
    }

    [Fact]
    public void Turning_the_admin_code_off_and_on_keeps_a_usable_code()
    {
        Admin();
        _service.SetRequireAdminCode(false);
        Assert.False(_service.Signup.RequireAdminCode);
        _service.SetRequireAdminCode(true);
        Assert.True(_service.Signup.RequireAdminCode);
        Assert.NotEmpty(_service.Signup.AdminCode);
    }

    [Fact]
    public void Ask_new_accounts_for_file_access_is_saved()
    {
        Admin();
        _service.SetAskForFileAccess(false);
        Assert.False(_service.Signup.AskForFileAccess);

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        Assert.False(reopened.Signup.AskForFileAccess);
    }

    // ---- manager permissions ----

    [Fact]
    public void A_manager_permission_survives_a_restart_and_changes_what_that_person_sees()
    {
        Admin();
        int manager = _service.Designations.First(d => d.AccessLevel == DesignationLevel.Manager).Id;
        UserRecord bilal = _service.AddPerson("Bilal Ahmed", "bilal@example.org", UserRole.User, manager, "pw-123456");
        Assert.False(_service.Can(Permissions.Settings, bilal));

        _service.SetManagerPermission(Permissions.Settings, true);
        Assert.True(_service.Can(Permissions.Settings, _service.Users.First(u => u.Id == bilal.Id)));

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        Assert.True(reopened.ManagerPermissions[Permissions.Settings]);
        Assert.True(reopened.Can(Permissions.Settings, reopened.Users.First(u => u.Id == bilal.Id)));
    }

    [Fact]
    public void Changing_a_permission_tells_the_window_to_re_apply_access()
    {
        Admin();
        int raised = 0;
        _service.AccessChanged += () => raised++;
        _service.SetManagerPermission(Permissions.Folders, false);
        _service.SetDesignationLevel(_service.Designations[0].Id, DesignationLevel.Manager);
        Assert.True(raised >= 2);
    }

    // ---- the user search page settings ----

    [Fact]
    public void Every_search_page_setting_is_saved_and_read_back()
    {
        Admin();
        _service.UpdateSearchPage(p =>
        {
            p.Title = "FindIt";
            p.Tagline = "Everything, fast";
            p.Placeholder = "Type a file name";
            p.ShowSummaries = false;
            p.ShowLocation = false;
            p.ShowQuickFilters = false;
            p.ShowRecentSearches = false;
            p.Compact = true;
        });

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        SearchPageConfig page = reopened.SearchPage;
        Assert.Equal("FindIt", page.Title);
        Assert.Equal("Everything, fast", page.Tagline);
        Assert.Equal("Type a file name", page.Placeholder);
        Assert.False(page.ShowSummaries);
        Assert.False(page.ShowLocation);
        Assert.False(page.ShowQuickFilters);
        Assert.False(page.ShowRecentSearches);
        Assert.True(page.Compact);
    }

    [Fact]
    public void Changing_a_search_page_setting_tells_the_user_page_to_redraw()
    {
        Admin();
        int raised = 0;
        _service.SearchPageChanged += () => raised++;
        _service.UpdateSearchPage(p => p.Compact = true);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Only_an_account_with_the_settings_permission_may_change_the_user_page()
    {
        Admin();
        UserRecord user = _service.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, _service.Designations[0].Id, "pw-123456");
        _service.SignIn(user.Email, "pw-123456", rememberMe: false);
        Assert.Throws<PermissionDeniedException>(() => _service.UpdateSearchPage(p => p.Title = "Nope"));
    }

    // ---- recent searches ----

    [Fact]
    public void Recent_searches_stop_being_offered_when_the_setting_is_off()
    {
        UserRecord admin = Admin();
        _service.Store.AddRecentSearch(admin.Id, "budget");
        Assert.Equal(new[] { "budget" }, _service.RecentSearches(admin.Id));

        _service.UpdateSearchPage(p => p.ShowRecentSearches = false);
        Assert.Empty(_service.RecentSearches(admin.Id));

        // And nothing new is written while it is off.
        _service.RememberSearch(admin.Id, "lecture");
        _service.UpdateSearchPage(p => p.ShowRecentSearches = true);
        Assert.Equal(new[] { "budget" }, _service.RecentSearches(admin.Id));
    }

    [Fact]
    public void Repeating_a_search_moves_it_to_the_front_rather_than_duplicating_it()
    {
        UserRecord admin = Admin();
        foreach (string q in new[] { "alpha", "beta", "gamma" }) _service.Store.AddRecentSearch(admin.Id, q);
        _service.Store.AddRecentSearch(admin.Id, "alpha");
        IReadOnlyList<string> recent = _service.RecentSearches(admin.Id);
        Assert.Equal(3, recent.Count);
        Assert.Equal("alpha", recent[0]);
    }

    // ---- the remembered session ----

    [Fact]
    public void Keep_me_signed_in_brings_the_account_back_after_a_restart()
    {
        UserRecord admin = Admin();
        _service.SignIn(admin.Email, "abcd1234", rememberMe: true);

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        UserRecord? restored = reopened.RestoreSession();
        Assert.NotNull(restored);
        Assert.Equal(admin.Email, restored!.Email);
    }

    [Fact]
    public void Signing_out_deletes_the_token_so_the_next_start_shows_sign_in()
    {
        UserRecord admin = Admin();
        _service.SignIn(admin.Email, "abcd1234", rememberMe: true);
        _service.SignOut();

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        Assert.Null(reopened.RestoreSession());
    }

    [Fact]
    public void Without_keep_me_signed_in_the_session_does_not_come_back()
    {
        UserRecord admin = Admin();
        _service.SignIn(admin.Email, "abcd1234", rememberMe: false);

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        Assert.Null(reopened.RestoreSession());
    }

    [Fact]
    public void A_remembered_session_for_an_account_that_was_turned_off_is_refused()
    {
        UserRecord admin = Admin();
        UserRecord other = _service.AddPerson("Ali Raza", "ali@example.org", UserRole.Admin, null, "pw-123456");
        _service.SignIn(other.Email, "pw-123456", rememberMe: true);
        // The first admin turns the second one off.
        _service.SignIn(admin.Email, "abcd1234", rememberMe: false);
        _service.TogglePerson(other.Id);

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        Assert.Null(reopened.RestoreSession());
    }

    // ---- routing by access level ----

    [Fact]
    public void Each_access_level_lands_on_the_right_first_screen()
    {
        // The permission each screen needs, in rail order — the same table the window routes with.
        (string Page, string Permission)[] order =
        {
            ("home", Permissions.Dashboard), ("search", Permissions.AdvancedSearch), ("folders", Permissions.Folders),
            ("activity", Permissions.Dashboard), ("benchmarks", Permissions.Dashboard), ("users", Permissions.UsersView),
            ("designations", Permissions.Designations), ("access", Permissions.Access), ("preferences", Permissions.Settings),
        };
        string FirstFor(UserRecord u) => order.FirstOrDefault(p => _service.Can(p.Permission, u)).Page ?? "search";

        UserRecord admin = Admin();
        Assert.Equal("home", FirstFor(admin));

        int managerDesignation = _service.Designations.First(d => d.AccessLevel == DesignationLevel.Manager).Id;
        UserRecord manager = _service.AddPerson("Bilal Ahmed", "bilal@example.org", UserRole.User, managerDesignation, "pw-123456");
        Assert.Equal("home", FirstFor(manager));

        // A manager with no dashboard falls through to the next screen they may open.
        _service.SetManagerPermission(Permissions.Dashboard, false);
        Assert.Equal("search", FirstFor(_service.Users.First(u => u.Id == manager.Id)));

        UserRecord user = _service.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, _service.Designations[0].Id, "pw-123456");
        // A User may open none of the management screens, so they get the user search page.
        Assert.All(order, p => Assert.False(_service.Can(p.Permission, user)));
    }

    // ---- the file-access flow's three endings ----

    [Theory]
    [InlineData(FileAccessState.Granted)]
    [InlineData(FileAccessState.Skipped)]
    [InlineData(FileAccessState.Denied)]
    public void Every_ending_of_the_file_access_flow_clears_the_first_run_flag(FileAccessState ending)
    {
        UserRecord admin = Admin();
        Assert.True(admin.FirstRunPending);
        _service.CompleteFileAccess(admin, ending);
        UserRecord after = _service.Users.First(u => u.Id == admin.Id);
        Assert.Equal(ending, after.FileAccess);
        Assert.False(after.FirstRunPending);
    }

    [Fact]
    public void An_account_an_admin_creates_is_asked_for_file_access_on_its_first_sign_in()
    {
        Admin();
        UserRecord created = _service.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, _service.Designations[0].Id, "pw-123456");
        Assert.True(created.FirstRunPending);
        Assert.Equal(FileAccessState.Pending, created.FileAccess);

        SignInResult result = _service.SignIn(created.Email, "pw-123456", rememberMe: false);
        Assert.Equal(SignInOutcome.Ok, result.Outcome);
        // The window starts the flow because the account still has FirstRunPending set.
        Assert.True(result.User!.FirstRunPending);
        Assert.True(_service.Signup.AskForFileAccess);
    }

    // ---- last active ----

    [Fact]
    public void Signing_in_updates_last_active()
    {
        UserRecord admin = Admin();
        _service.Store.TouchLastActive(admin.Id, DateTime.Now.AddDays(-3));
        DateTime before = _service.Store.FindById(admin.Id)!.LastActiveAt;
        _service.SignIn(admin.Email, "abcd1234", rememberMe: false);
        Assert.True(_service.Current!.LastActiveAt > before);
    }
}
