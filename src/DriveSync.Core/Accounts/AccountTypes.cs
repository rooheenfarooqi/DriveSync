namespace DriveSync.Core.Accounts;

/// <summary>What an account is: an Admin, or a User whose designation decides the rest.</summary>
public enum UserRole { Admin, User }

/// <summary>Whether an account can sign in.</summary>
public enum UserStatus { Active, Disabled }

/// <summary>How far the one-time "Allow Access to Your Files" flow got.</summary>
public enum FileAccessState { Pending, Granted, Skipped, Denied }

/// <summary>What a designation grants. A User designation is search only.</summary>
public enum DesignationLevel { User, Manager }

/// <summary>What the signed-in account may do, worked out from its role and its designation.</summary>
public enum AccessLevel { Admin, Manager, User }

/// <summary>One account, as saved in the users table. The password is only ever a PBKDF2 hash and its salt.</summary>
public sealed class UserRecord
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public byte[] PasswordHash { get; set; } = Array.Empty<byte>();
    public byte[] PasswordSalt { get; set; } = Array.Empty<byte>();
    public UserRole Role { get; set; } = UserRole.User;

    /// <summary>The designation of a User; null for admins.</summary>
    public int? DesignationId { get; set; }
    public UserStatus Status { get; set; } = UserStatus.Active;
    public FileAccessState FileAccess { get; set; } = FileAccessState.Pending;

    /// <summary>True until the file-access flow has run once for this account.</summary>
    public bool FirstRunPending { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastActiveAt { get; set; } = DateTime.Now;

    /// <summary>"Sara Khan" gives "Sara"; used by the welcome toast and the title bar.</summary>
    public string FirstName
    {
        get
        {
            string[] parts = FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[0] : FullName;
        }
    }

    /// <summary>"Sara Khan" gives "SK" — the avatar's letters.</summary>
    public string Initials
    {
        get
        {
            string[] words = FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "?";
            string letters = string.Concat(words.Take(2).Select(w => char.ToUpperInvariant(w[0])));
            return letters.Length == 0 ? "?" : letters;
        }
    }

    public UserRecord Clone() => (UserRecord)MemberwiseClone();
}

/// <summary>A job title people pick when they sign up. Samples are the five DriveSync ships with.</summary>
public sealed class DesignationRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public DesignationLevel AccessLevel { get; set; } = DesignationLevel.User;

    /// <summary>False means it is still one of the samples, shown with the "Sample" pill.</summary>
    public bool IsApproved { get; set; }

    public DesignationRecord Clone() => (DesignationRecord)MemberwiseClone();
}

/// <summary>What sign-up asks for (Access &amp; roles → Sign-up rules).</summary>
public sealed class SignupRules
{
    public bool RequireAdminCode { get; set; } = true;
    public string AdminCode { get; set; } = "";
    public bool AskForFileAccess { get; set; } = true;

    public SignupRules Clone() => (SignupRules)MemberwiseClone();
}

/// <summary>Everything Settings → User search page controls.</summary>
public sealed class SearchPageConfig
{
    public string Title { get; set; } = "DriveSync";
    public string Tagline { get; set; } = "Find any file in a blink";
    public string Placeholder { get; set; } = "Search your files by name or folder";
    public bool ShowSummaries { get; set; } = true;
    public bool ShowLocation { get; set; } = true;
    public bool ShowQuickFilters { get; set; } = true;
    public bool ShowRecentSearches { get; set; } = true;

    /// <summary>False is the design's "Comfortable" spacing, true is "Compact".</summary>
    public bool Compact { get; set; }

    public SearchPageConfig Clone() => (SearchPageConfig)MemberwiseClone();
}

/// <summary>One folder a person shared through the file-access flow.</summary>
public sealed record FolderGrant(int UserId, string FolderPath, DateTime GrantedAt);

/// <summary>The permission keys and their labels, exactly as the Access &amp; roles table lists them.</summary>
public sealed record Permission(string Group, string Key, string Label, string Description, bool AlwaysOn = false, bool AdminOnly = false);

/// <summary>The permission table of the design, in its order.</summary>
public static class Permissions
{
    public const string Search = "search";
    public const string Open = "open";
    public const string Dashboard = "dashboard";
    public const string Folders = "folders";
    public const string AdvancedSearch = "adv_search";
    public const string Settings = "settings";
    public const string UsersView = "users_view";
    public const string UsersManage = "users_manage";
    public const string Designations = "designations";
    public const string Access = "access";

    public static readonly IReadOnlyList<Permission> All = new[]
    {
        new Permission("Search", Search, "Search indexed files", "Use the search page, filters and result previews.", AlwaysOn: true),
        new Permission("Search", Open, "Open files and read summaries", "Open results and see their summaries.", AlwaysOn: true),
        new Permission("Management", Dashboard, "See the dashboard and indexing status", "Home, Live activity and Benchmarks."),
        new Permission("Management", Folders, "Manage indexed folders", "Add, pause, rescan and remove folders; edit exclusions."),
        new Permission("Management", AdvancedSearch, "Use advanced search", "Operators, lookup timing and the full preview pane."),
        new Permission("Management", Settings, "Change system settings", "Indexing, privacy, appearance and the user search page."),
        new Permission("People", UsersView, "View people", "See accounts, roles and designations."),
        new Permission("People", UsersManage, "Add, edit and disable people", "Create accounts, change roles, reset passwords."),
        new Permission("People", Designations, "Manage designations", "Add, rename and remove designations."),
        new Permission("People", Access, "Change roles and permissions", "This page. Always limited to admins.", AdminOnly: true),
    };

    /// <summary>The manager permissions an admin can switch on, in table order.</summary>
    public static IEnumerable<Permission> ManagerEditable => All.Where(p => !p.AlwaysOn && !p.AdminOnly);

    public static Permission? Find(string key) => All.FirstOrDefault(p => p.Key == key);

    /// <summary>The defaults the design ships: dashboard, folders, advanced search and View people on.</summary>
    public static Dictionary<string, bool> ManagerDefaults() => new()
    {
        [Dashboard] = true,
        [Folders] = true,
        [AdvancedSearch] = true,
        [Settings] = false,
        [UsersView] = true,
        [UsersManage] = false,
        [Designations] = false,
        [Access] = false,
    };
}

/// <summary>Thrown when a service call is made without the permission it needs.</summary>
public sealed class PermissionDeniedException : Exception
{
    public PermissionDeniedException(string permission)
        : base($"This account doesn't have permission to do that ({permission}).")
    {
        Permission = permission;
    }

    public string Permission { get; }
}
