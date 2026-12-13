using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Shell;

/// <summary>Which of the three shells the window is showing.</summary>
public enum ShellMode
{
    /// <summary>Nobody is signed in: the sign-in / sign-up layout.</summary>
    Auth,

    /// <summary>A User (or an admin previewing): the user search page only.</summary>
    User,

    /// <summary>An Admin or Manager: the full DriveSync window.</summary>
    Staff,
}

/// <summary>
/// Shortcuts to the signed-in account for the pages and dialogs, matching the prototype's helpers
/// (me(), can(), levelOf(), canView(), firstView()).
/// </summary>
public static class Session
{
    public static AccountService Accounts => App.Accounts;

    public static UserRecord? Me => Accounts.Current;

    public static bool Can(string permission) => Accounts.Can(permission);

    public static AccessLevel Level => Accounts.CurrentLevel;

    public static SearchPageConfig Page => Accounts.SearchPage;

    /// <summary>Which shell the window should show right now.</summary>
    public static ShellMode Mode
    {
        get
        {
            UserRecord? me = Me;
            if (me == null) return ShellMode.Auth;
            return Accounts.CurrentLevel == AccessLevel.User || Accounts.PreviewingUserPage ? ShellMode.User : ShellMode.Staff;
        }
    }

    /// <summary>The permission each page needs, from the prototype's VIEW_PERM.</summary>
    public static readonly Dictionary<string, string> PagePermission = new()
    {
        ["home"] = Permissions.Dashboard,
        ["search"] = Permissions.AdvancedSearch,
        ["folders"] = Permissions.Folders,
        ["activity"] = Permissions.Dashboard,
        ["benchmarks"] = Permissions.Dashboard,
        ["users"] = Permissions.UsersView,
        ["designations"] = Permissions.Designations,
        ["access"] = Permissions.Access,
        ["preferences"] = Permissions.Settings,
    };

    /// <summary>The order pages appear in the navigation rail, which Alt+1–9 follows.</summary>
    public static readonly string[] PageOrder =
        { "home", "search", "folders", "activity", "benchmarks", "users", "designations", "access", "preferences" };

    public static bool CanView(string page) =>
        Mode == ShellMode.Staff && PagePermission.TryGetValue(page, out string? p) && Can(p);

    /// <summary>The pages this account may open, in rail order. Alt+1–9 and the redirect use this.</summary>
    public static IReadOnlyList<string> AllowedPages => PageOrder.Where(CanView).ToList();

    /// <summary>The first screen this account is allowed to see.</summary>
    public static string FirstAllowedPage => PageOrder.FirstOrDefault(CanView) ?? "search";

    /// <summary>"Admin", "Manager" or the designation's name — the pill in the account menu.</summary>
    public static string RoleLabel(UserRecord user) => Accounts.RoleLabel(user);

    /// <summary>The pill colour for an access level, as in the prototype.</summary>
    public static string LevelPillKind(AccessLevel level) => level switch
    {
        AccessLevel.Admin => "acc",
        AccessLevel.Manager => "ok",
        _ => "mut",
    };

    /// <summary>
    /// Whose results these are. Folders a person shares belong to that account, so every signed-in
    /// account — admins included — sees the organisation folders plus its own, and never another
    /// person's private folders.
    /// </summary>
    public static int SearchOwnerId => Me?.Id ?? 0;

    /// <summary>The folders a person may filter by: organisation folders plus their own.</summary>
    public static IReadOnlyList<IndexedFolder> VisibleFolders =>
        Me is { } me ? App.Service.FoldersVisibleTo(me.Id) : App.Service.Folders;

    /// <summary>"Documents (Hina)" reads as "Documents" in the Location filter, as in the prototype.</summary>
    public static string FolderLabel(IndexedFolder folder)
    {
        if (!folder.IsPrivate) return folder.Name;
        int bracket = folder.Name.LastIndexOf(" (", StringComparison.Ordinal);
        return bracket > 0 && folder.Name.EndsWith(')') ? folder.Name[..bracket] : folder.Name;
    }
}
