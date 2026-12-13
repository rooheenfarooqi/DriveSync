using DriveSync.Core.Accounts;
using Xunit;

namespace DriveSync.Tests;

/// <summary>A throw-away database in the temp folder, deleted when the test finishes.</summary>
public sealed class TempDatabase : IDisposable
{
    public TempDatabase()
    {
        Folder = Path.Combine(Path.GetTempPath(), "DriveSyncTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        Path_ = Path.Combine(Folder, "index.db");
    }

    public string Folder { get; }
    public string Path_ { get; }

    public AccountService NewService()
    {
        var service = new AccountService(Path_);
#pragma warning disable xUnit1031 // one-off set-up, not inside a test body
        service.LoadAsync().GetAwaiter().GetResult();
#pragma warning restore xUnit1031
        return service;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); }
        catch (IOException) { /* a file is still held; the temp folder is cleaned up by Windows */ }
    }
}

public class PasswordHasherTests
{
    [Fact]
    public void Accepts_the_right_password_and_rejects_a_wrong_one()
    {
        var (hash, salt) = PasswordHasher.Create("correct horse 42");
        Assert.True(PasswordHasher.Verify("correct horse 42", hash, salt));
        Assert.False(PasswordHasher.Verify("correct horse 43", hash, salt));
        Assert.False(PasswordHasher.Verify("", hash, salt));
    }

    [Fact]
    public void Uses_a_different_salt_for_every_account()
    {
        var (hashA, saltA) = PasswordHasher.Create("same-password-1");
        var (hashB, saltB) = PasswordHasher.Create("same-password-1");
        Assert.NotEqual(saltA, saltB);
        Assert.NotEqual(hashA, hashB);
    }

    [Fact]
    public void Meets_the_sizes_and_the_iteration_count_the_design_asks_for()
    {
        var (hash, salt) = PasswordHasher.Create("abcd1234");
        Assert.Equal(16, salt.Length);
        Assert.Equal(32, hash.Length);
        Assert.True(PasswordHasher.Iterations >= 100_000);
    }

    [Fact]
    public void Never_keeps_the_password_itself()
    {
        var (hash, salt) = PasswordHasher.Create("hunter2is8chars");
        string bytes = Convert.ToHexString(hash) + Convert.ToHexString(salt);
        Assert.DoesNotContain(Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes("hunter2is8chars")), bytes);
    }

    [Fact]
    public void Makes_readable_temporary_passwords_and_admin_codes()
    {
        Assert.Matches("^[a-z]+-[0-9]{4}$", PasswordHasher.TemporaryPassword());
        Assert.Matches("^DS-[A-Z0-9]{4}-[0-9]{4}$", PasswordHasher.NewAdminCode());
    }
}

public class PermissionTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly AccountService _service;

    public PermissionTests() => _service = _db.NewService();

    public void Dispose() => _db.Dispose();

    private UserRecord Admin() => _service.SignUp("Root Admin", "root@example.org", "abcd1234", UserRole.Admin, null);

    /// <summary>Signing up signs that person in, so this puts the admin back in the chair afterwards.</summary>
    private UserRecord Person(string name, string email, string designation)
    {
        int id = _service.Designations.First(d => d.Name == designation).Id;
        UserRecord created = _service.SignUp(name, email, "abcd1234", UserRole.User, id);
        _service.SignIn("root@example.org", "abcd1234", rememberMe: false);
        return created;
    }

    [Fact]
    public void Admin_has_every_permission()
    {
        UserRecord admin = Admin();
        Assert.Equal(AccessLevel.Admin, _service.LevelOf(admin));
        foreach (Permission p in Permissions.All)
            Assert.True(_service.Can(p.Key, admin), p.Key);
    }

    [Fact]
    public void User_has_only_search_and_open()
    {
        Admin();
        UserRecord user = Person("Hina Tariq", "hina@example.org", "Developer");
        Assert.Equal(AccessLevel.User, _service.LevelOf(user));
        Assert.True(_service.Can(Permissions.Search, user));
        Assert.True(_service.Can(Permissions.Open, user));
        foreach (Permission p in Permissions.All.Where(x => !x.AlwaysOn))
            Assert.False(_service.Can(p.Key, user), p.Key);
    }

    [Fact]
    public void A_manager_designation_gives_the_default_manager_permissions()
    {
        Admin();
        UserRecord manager = Person("Bilal Ahmed", "bilal@example.org", "Manager");
        Assert.Equal(AccessLevel.Manager, _service.LevelOf(manager));
        Assert.True(_service.Can(Permissions.Dashboard, manager));
        Assert.True(_service.Can(Permissions.Folders, manager));
        Assert.True(_service.Can(Permissions.AdvancedSearch, manager));
        Assert.True(_service.Can(Permissions.UsersView, manager));
        Assert.False(_service.Can(Permissions.Settings, manager));
        Assert.False(_service.Can(Permissions.UsersManage, manager));
        Assert.False(_service.Can(Permissions.Designations, manager));
    }

    [Fact]
    public void Managers_never_get_the_admin_only_permission()
    {
        Admin();
        UserRecord manager = Person("Bilal Ahmed", "bilal@example.org", "Manager");
        _service.SetManagerPermission(Permissions.Access, true);
        Assert.False(_service.Can(Permissions.Access, manager));
    }

    [Fact]
    public void Turning_on_manage_people_also_turns_on_view_people()
    {
        Admin();
        _service.SetManagerPermission(Permissions.UsersView, false);
        _service.SetManagerPermission(Permissions.UsersManage, true);
        Assert.True(_service.ManagerPermissions[Permissions.UsersView]);
        Assert.True(_service.ManagerPermissions[Permissions.UsersManage]);
    }

    [Fact]
    public void Turning_off_view_people_also_turns_off_manage_people()
    {
        Admin();
        _service.SetManagerPermission(Permissions.UsersManage, true);
        _service.SetManagerPermission(Permissions.UsersView, false);
        Assert.False(_service.ManagerPermissions[Permissions.UsersView]);
        Assert.False(_service.ManagerPermissions[Permissions.UsersManage]);
    }

    [Fact]
    public void Changing_a_designation_to_manager_takes_effect_at_once()
    {
        Admin();
        UserRecord user = Person("Hina Tariq", "hina@example.org", "Developer");
        Assert.Equal(AccessLevel.User, _service.LevelOf(user));
        int developer = _service.Designations.First(d => d.Name == "Developer").Id;
        _service.SetDesignationLevel(developer, DesignationLevel.Manager);
        UserRecord reread = _service.Users.First(u => u.Id == user.Id);
        Assert.Equal(AccessLevel.Manager, _service.LevelOf(reread));
    }

    [Fact]
    public void A_management_call_without_the_permission_is_refused_by_the_service()
    {
        Admin();
        UserRecord user = Person("Hina Tariq", "hina@example.org", "Developer");
        _service.SignIn(user.Email, "abcd1234", rememberMe: false);
        Assert.Throws<PermissionDeniedException>(() => _service.ListPeople());
        Assert.Throws<PermissionDeniedException>(() => _service.AddPerson("X Y", "x@example.org", UserRole.User, null, "pw-1234"));
        Assert.Throws<PermissionDeniedException>(() => _service.SetManagerPermission(Permissions.Settings, true));
        Assert.Throws<PermissionDeniedException>(() => _service.AddDesignation("Team Lead", DesignationLevel.User));
        Assert.Throws<PermissionDeniedException>(() => _service.NewAdminCode());
    }

    [Fact]
    public void A_disabled_account_can_do_nothing_and_cannot_sign_in()
    {
        UserRecord admin = Admin();
        UserRecord user = Person("Zara Malik", "zara@example.org", "Employee");
        _service.SignIn(admin.Email, "abcd1234", rememberMe: false);
        _service.TogglePerson(user.Id);
        UserRecord disabled = _service.Users.First(u => u.Id == user.Id);
        Assert.Equal(UserStatus.Disabled, disabled.Status);
        Assert.False(_service.Can(Permissions.Search, disabled));
        Assert.Equal(SignInOutcome.Disabled, _service.SignIn(user.Email, "abcd1234", false).Outcome);
    }
}

public class LastAdminTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly AccountService _service;
    private readonly UserRecord _admin;

    public LastAdminTests()
    {
        _service = _db.NewService();
        _admin = _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void The_last_active_admin_cannot_be_demoted()
    {
        Assert.True(_service.IsLastActiveAdmin(_admin));
        int designation = _service.Designations.First().Id;
        Assert.Throws<InvalidOperationException>(() =>
            _service.UpdatePerson(_admin.Id, _admin.FullName, _admin.Email, UserRole.User, designation, null));
    }

    [Fact]
    public void The_last_active_admin_cannot_be_turned_off()
    {
        Assert.Throws<InvalidOperationException>(() => _service.TogglePerson(_admin.Id));
    }

    [Fact]
    public void The_last_active_admin_cannot_be_deleted()
    {
        Assert.Throws<InvalidOperationException>(() => _service.DeletePerson(_admin.Id));
    }

    [Fact]
    public void A_second_admin_frees_the_first_one()
    {
        UserRecord second = _service.AddPerson("Ali Raza", "ali@example.org", UserRole.Admin, null, "pw-123456");
        Assert.Equal(2, _service.ActiveAdminCount);
        Assert.False(_service.IsLastActiveAdmin(_admin));
        _service.TogglePerson(_admin.Id);
        Assert.Equal(1, _service.ActiveAdminCount);
        // Turning off your own account signs out what it could do, so the second admin takes over here.
        Assert.Equal(SignInOutcome.Ok, _service.SignIn(second.Email, "pw-123456", rememberMe: false).Outcome);
        // Now the second one is the last and is protected in turn.
        Assert.Throws<InvalidOperationException>(() => _service.TogglePerson(second.Id));
    }

    [Fact]
    public void A_turned_off_admin_does_not_count_as_the_last_one()
    {
        UserRecord second = _service.AddPerson("Ali Raza", "ali@example.org", UserRole.Admin, null, "pw-123456");
        _service.TogglePerson(second.Id);
        Assert.Equal(1, _service.ActiveAdminCount);
        Assert.True(_service.IsLastActiveAdmin(_admin));
        Assert.False(_service.IsLastActiveAdmin(_service.Users.First(u => u.Id == second.Id)));
    }
}

public class DesignationTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly AccountService _service;

    public DesignationTests()
    {
        _service = _db.NewService();
        _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void The_five_samples_are_seeded_in_order_and_marked_as_samples()
    {
        string[] names = _service.Designations.Select(d => d.Name).ToArray();
        Assert.Equal(new[] { "Employee", "Manager", "Developer", "HR", "General Staff" }, names);
        Assert.All(_service.Designations, d => Assert.False(d.IsApproved));
        Assert.Equal(DesignationLevel.Manager, _service.Designations.First(d => d.Name == "Manager").AccessLevel);
    }

    [Fact]
    public void Replacing_the_list_keeps_ids_approves_everything_and_reads_the_star()
    {
        int employeeId = _service.Designations.First(d => d.Name == "Employee").Id;
        AccountService.ReplacePlan plan = _service.PlanReplaceDesignations("Officer\nSenior Officer\nDeputy Director *\nEmployee");
        _service.ApplyReplaceDesignations(plan);

        IReadOnlyList<DesignationRecord> after = _service.Designations;
        Assert.Equal(new[] { "Officer", "Senior Officer", "Deputy Director", "Employee" }, after.Select(d => d.Name));
        Assert.All(after, d => Assert.True(d.IsApproved));
        Assert.Equal(DesignationLevel.Manager, after.First(d => d.Name == "Deputy Director").AccessLevel);
        // "Employee" was in the list before, so it keeps its id and nobody loses their designation.
        Assert.Equal(employeeId, after.First(d => d.Name == "Employee").Id);
    }

    [Fact]
    public void Replacing_the_list_keeps_designations_people_are_still_using()
    {
        int developer = _service.Designations.First(d => d.Name == "Developer").Id;
        _service.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, developer, "pw-123456");

        AccountService.ReplacePlan plan = _service.PlanReplaceDesignations("Officer\nSenior Officer");
        Assert.Equal(new[] { "Developer" }, plan.Kept.Select(d => d.Name));
        _service.ApplyReplaceDesignations(plan);

        Assert.Equal(new[] { "Officer", "Senior Officer", "Developer" }, _service.Designations.Select(d => d.Name));
        // The person keeps working: their designation id still resolves.
        UserRecord hina = _service.Users.First(u => u.Email == "hina@example.org");
        Assert.Equal(developer, hina.DesignationId);
        Assert.Equal("Developer", _service.DesignationOf(hina)!.Name);
    }

    [Fact]
    public void Replacing_the_list_ignores_blank_and_repeated_lines()
    {
        AccountService.ReplacePlan plan = _service.PlanReplaceDesignations("Officer\n\n  \nOfficer\nClerk\n");
        Assert.Equal(new[] { "Officer", "Clerk" }, plan.Result.Select(d => d.Name));
    }

    [Fact]
    public void A_designation_in_use_cannot_be_deleted()
    {
        int hr = _service.Designations.First(d => d.Name == "HR").Id;
        _service.AddPerson("Usman Ali", "usman@example.org", UserRole.User, hr, "pw-123456");
        Assert.Throws<InvalidOperationException>(() => _service.DeleteDesignation(hr));
    }

    [Fact]
    public void The_last_designation_cannot_be_deleted()
    {
        foreach (DesignationRecord d in _service.Designations.Skip(1).ToList())
            _service.DeleteDesignation(d.Id);
        Assert.Single(_service.Designations);
        Assert.Throws<InvalidOperationException>(() => _service.DeleteDesignation(_service.Designations[0].Id));
    }

    [Fact]
    public void Move_up_changes_the_order_people_see_on_the_sign_up_form()
    {
        int developer = _service.Designations.First(d => d.Name == "Developer").Id;
        _service.MoveDesignationUp(developer);
        Assert.Equal(new[] { "Employee", "Developer", "Manager", "HR", "General Staff" }, _service.Designations.Select(d => d.Name));
    }
}

public class SignUpAndSessionTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly AccountService _service;

    public SignUpAndSessionTests() => _service = _db.NewService();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void The_first_admin_needs_no_code()
    {
        Assert.True(_service.NeedsFirstAdmin);
        _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        Assert.False(_service.NeedsFirstAdmin);
    }

    [Fact]
    public void A_new_account_is_pending_file_access_and_asked_on_first_run()
    {
        UserRecord u = _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        Assert.Equal(FileAccessState.Pending, u.FileAccess);
        Assert.True(u.FirstRunPending);
        _service.CompleteFileAccess(u, FileAccessState.Skipped);
        UserRecord after = _service.Users.First(x => x.Id == u.Id);
        Assert.Equal(FileAccessState.Skipped, after.FileAccess);
        Assert.False(after.FirstRunPending);
    }

    [Fact]
    public void Email_is_compared_without_case()
    {
        _service.SignUp("Sara Khan", "Sara.Khan@Example.org", "abcd1234", UserRole.Admin, null);
        Assert.True(_service.EmailInUse("sara.khan@example.org"));
        Assert.Equal(SignInOutcome.Ok, _service.SignIn("SARA.KHAN@EXAMPLE.ORG", "abcd1234", false).Outcome);
    }

    [Fact]
    public void A_wrong_password_gives_one_combined_no_match_outcome()
    {
        _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        Assert.Equal(SignInOutcome.NoMatch, _service.SignIn("sara@example.org", "wrong-one", false).Outcome);
        Assert.Equal(SignInOutcome.NoMatch, _service.SignIn("nobody@example.org", "abcd1234", false).Outcome);
    }

    [Fact]
    public void Recent_searches_keep_only_the_newest_eight_per_person()
    {
        UserRecord u = _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        for (int i = 1; i <= 12; i++) _service.Store.AddRecentSearch(u.Id, "query " + i);
        IReadOnlyList<string> recent = _service.RecentSearches(u.Id);
        Assert.Equal(8, recent.Count);
        Assert.Equal("query 12", recent[0]);
        Assert.DoesNotContain("query 1", recent);
    }

    [Fact]
    public void One_persons_recent_searches_are_never_anothers()
    {
        UserRecord a = _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        UserRecord b = _service.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, _service.Designations[0].Id, "pw-123456");
        _service.Store.AddRecentSearch(a.Id, "sara only");
        _service.Store.AddRecentSearch(b.Id, "hina only");
        Assert.Equal(new[] { "sara only" }, _service.RecentSearches(a.Id));
        Assert.Equal(new[] { "hina only" }, _service.RecentSearches(b.Id));
    }

    [Fact]
    public void Shared_folders_belong_to_the_account_that_shared_them()
    {
        UserRecord a = _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        UserRecord b = _service.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, _service.Designations[0].Id, "pw-123456");
        _service.AddGrants(a, new[] { @"C:\Users\Sara\Documents" });
        _service.AddGrants(b, new[] { @"C:\Users\Hina\Documents" });
        Assert.Equal(new[] { @"C:\Users\Sara\Documents" }, _service.GrantsOf(a.Id).Select(g => g.FolderPath));
        Assert.Equal(new[] { @"C:\Users\Hina\Documents" }, _service.GrantsOf(b.Id).Select(g => g.FolderPath));
    }

    [Fact]
    public void Removing_the_last_shared_folder_sets_file_access_back_to_not_shared()
    {
        UserRecord u = _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        _service.AddGrants(u, new[] { @"C:\Users\Sara\Documents" });
        _service.CompleteFileAccess(u, FileAccessState.Granted);
        _service.RemoveGrant(u, @"C:\Users\Sara\Documents");
        Assert.Empty(_service.GrantsOf(u.Id));
        Assert.Equal(FileAccessState.Skipped, _service.Users.First(x => x.Id == u.Id).FileAccess);
    }

    [Fact]
    public void Everything_survives_a_restart()
    {
#pragma warning disable xUnit1031 // loading is a one-off at start-up; blocking here keeps the test readable
        UserRecord u = _service.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        _service.AddGrants(u, new[] { @"C:\Work" });
        _service.AddDesignation("Team Lead", DesignationLevel.Manager);
        _service.UpdateSearchPage(p => p.Tagline = "Find it fast");

        var reopened = new AccountService(_db.Path_);
        reopened.LoadAsync().GetAwaiter().GetResult();
        Assert.Contains(reopened.Users, x => x.Email == "sara@example.org");
        Assert.Contains(reopened.Designations, d => d.Name == "Team Lead" && d.AccessLevel == DesignationLevel.Manager);
        Assert.Equal("Find it fast", reopened.SearchPage.Tagline);
        Assert.Equal(new[] { @"C:\Work" }, reopened.GrantsOf(u.Id).Select(g => g.FolderPath));
        Assert.Equal(SignInOutcome.Ok, reopened.SignIn("sara@example.org", "abcd1234", false).Outcome);
#pragma warning restore xUnit1031
    }
}

public class AccountRulesTests
{
    [Theory]
    [InlineData("", "Enter your email address.")]
    [InlineData("   ", "Enter your email address.")]
    [InlineData("nope", "Enter an email address like name@company.com.")]
    [InlineData("a@b", "Enter an email address like name@company.com.")]
    [InlineData("sara@example.org", null)]
    public void Sign_in_email_messages_match_the_prototype(string input, string? expected) =>
        Assert.Equal(expected, AccountRules.SignInEmail(input));

    [Fact]
    public void Sign_in_password_message_matches_the_prototype()
    {
        Assert.Equal("Enter your password.", AccountRules.SignInPassword(""));
        Assert.Null(AccountRules.SignInPassword("x"));
    }

    [Theory]
    [InlineData("short1", "Use at least 8 characters, including a letter and a number.")]
    [InlineData("alllettersonly", "Use at least 8 characters, including a letter and a number.")]
    [InlineData("12345678", "Use at least 8 characters, including a letter and a number.")]
    [InlineData("abcd1234", null)]
    public void Password_rules_match_the_prototype(string input, string? expected) =>
        Assert.Equal(expected, AccountRules.Password(input));

    [Fact]
    public void Confirm_password_must_match()
    {
        Assert.Equal("The passwords don't match.", AccountRules.ConfirmPassword("abcd1234", ""));
        Assert.Equal("The passwords don't match.", AccountRules.ConfirmPassword("abcd1234", "abcd12345"));
        Assert.Null(AccountRules.ConfirmPassword("abcd1234", "abcd1234"));
    }

    [Fact]
    public void Name_needs_two_characters()
    {
        Assert.Equal("Enter your full name.", AccountRules.FullName("A"));
        Assert.Equal("Enter their full name.", AccountRules.PersonName(" "));
        Assert.Null(AccountRules.FullName("Jo"));
    }

    [Fact]
    public void An_email_already_in_use_is_reported_differently_on_each_form()
    {
        Assert.Equal("An account with this email already exists. Sign in instead.", AccountRules.SignUpEmail("a@b.com", inUse: true));
        Assert.Equal("Someone already uses this email.", AccountRules.PersonEmail("a@b.com", inUse: true));
    }

    [Fact]
    public void The_admin_code_is_compared_without_case()
    {
        Assert.True(AccountRules.AdminCodeMatches(" ds-abcd-1234 ", "DS-ABCD-1234"));
        Assert.False(AccountRules.AdminCodeMatches("DS-ABCD-1235", "DS-ABCD-1234"));
    }

    [Theory]
    [InlineData("", 0, "")]
    [InlineData("abc", 0, "Use 8 or more characters with letters and numbers.")]
    [InlineData("abcd1234", 2, "Good. Longer is stronger.")]
    [InlineData("Abcd1234!xyz", 4, "Strong password.")]
    public void The_strength_meter_matches_the_prototype(string password, int segments, string hint)
    {
        Assert.Equal(segments, AccountRules.Strength(password));
        Assert.Equal(hint, AccountRules.StrengthHint(password));
    }

    [Fact]
    public void A_shared_folder_path_must_start_with_a_drive_letter()
    {
        var none = Array.Empty<string>();
        Assert.Equal(@"Use a full folder path that starts with a drive letter, like D:\Work.",
            AccountRules.SharedFolderPath("Documents", none).Error);
        Assert.Equal(@"D:\Work", AccountRules.SharedFolderPath(@" D:/Work\ ", none).Path);
        Assert.Equal("That folder is already in the list.",
            AccountRules.SharedFolderPath(@"D:\Work", new[] { @"d:\work" }).Error);
    }
}
