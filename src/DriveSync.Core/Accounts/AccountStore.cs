using Microsoft.Data.Sqlite;

namespace DriveSync.Core.Accounts;

/// <summary>
/// The accounts half of the SQLite database: people, designations, manager permissions, sign-up rules,
/// shared folders, recent searches and the user search page settings.
///
/// It uses the same file as the index (%LOCALAPPDATA%\DriveSync\index.db) but its own tables, so
/// rebuilding or clearing the index never touches an account. Every call opens and closes its own
/// connection, and writes take a lock, exactly like <see cref="Storage.IndexStore"/>.
/// </summary>
public sealed class AccountStore
{
    private const int AccountSchemaVersion = 1;
    private readonly string _path;
    private readonly object _writeLock = new();

    public AccountStore(string databasePath) => _path = databasePath;

    public string FilePath => _path;

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var c = new SqliteConnection($"Data Source={_path};Cache=Shared");
        c.Open();
        Execute(c, "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA foreign_keys = ON;");
        return c;
    }

    // ==================================================================
    // Migrations
    // ==================================================================

    /// <summary>Creates the account tables and seeds the designations, permissions and defaults.</summary>
    public void EnsureSchema()
    {
        lock (_writeLock)
        {
            using var c = Open();
            Execute(c, """
                CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT);

                CREATE TABLE IF NOT EXISTS designations (
                    id          INTEGER PRIMARY KEY AUTOINCREMENT,
                    name        TEXT NOT NULL COLLATE NOCASE UNIQUE,
                    sort_order  INTEGER NOT NULL,
                    level       TEXT NOT NULL,
                    approved    INTEGER NOT NULL);

                CREATE TABLE IF NOT EXISTS users (
                    id             INTEGER PRIMARY KEY AUTOINCREMENT,
                    full_name      TEXT NOT NULL,
                    email          TEXT NOT NULL COLLATE NOCASE UNIQUE,
                    password_hash  BLOB NOT NULL,
                    password_salt  BLOB NOT NULL,
                    role           TEXT NOT NULL,
                    designation_id INTEGER REFERENCES designations(id) ON DELETE SET NULL,
                    status         TEXT NOT NULL,
                    file_access    TEXT NOT NULL,
                    first_run      INTEGER NOT NULL,
                    created_at     INTEGER NOT NULL,
                    last_active_at INTEGER NOT NULL);

                CREATE TABLE IF NOT EXISTS manager_permissions (
                    permission_key TEXT PRIMARY KEY,
                    enabled        INTEGER NOT NULL);

                CREATE TABLE IF NOT EXISTS signup_rules (
                    id                INTEGER PRIMARY KEY CHECK (id = 1),
                    require_admin_code INTEGER NOT NULL,
                    admin_code        TEXT NOT NULL,
                    ask_for_file_access INTEGER NOT NULL);

                CREATE TABLE IF NOT EXISTS user_folder_grants (
                    user_id     INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                    folder_path TEXT NOT NULL COLLATE NOCASE,
                    granted_at  INTEGER NOT NULL,
                    PRIMARY KEY (user_id, folder_path));

                CREATE TABLE IF NOT EXISTS recent_searches (
                    user_id     INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                    query       TEXT NOT NULL COLLATE NOCASE,
                    searched_at INTEGER NOT NULL,
                    PRIMARY KEY (user_id, query));

                CREATE TABLE IF NOT EXISTS search_page_config (
                    id          INTEGER PRIMARY KEY CHECK (id = 1),
                    title       TEXT NOT NULL,
                    tagline     TEXT NOT NULL,
                    placeholder TEXT NOT NULL,
                    summaries   INTEGER NOT NULL,
                    location    INTEGER NOT NULL,
                    quick_filters INTEGER NOT NULL,
                    recent      INTEGER NOT NULL,
                    compact     INTEGER NOT NULL);

                CREATE TABLE IF NOT EXISTS sessions (
                    id      INTEGER PRIMARY KEY CHECK (id = 1),
                    user_id INTEGER NOT NULL,
                    token   BLOB NOT NULL);

                CREATE INDEX IF NOT EXISTS users_by_designation ON users (designation_id);
                CREATE INDEX IF NOT EXISTS recent_by_user ON recent_searches (user_id, searched_at DESC);
                """);
            SetMeta(c, "accounts_schema", AccountSchemaVersion.ToString());
        }
        EnsureSeeded();
    }

    /// <summary>Puts the sample designations, the default manager permissions and the defaults in place once.</summary>
    private void EnsureSeeded()
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();

            if (Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM designations", tx)) == 0)
            {
                (string Name, DesignationLevel Level)[] samples =
                {
                    ("Employee", DesignationLevel.User),
                    ("Manager", DesignationLevel.Manager),
                    ("Developer", DesignationLevel.User),
                    ("HR", DesignationLevel.User),
                    ("General Staff", DesignationLevel.User),
                };
                using var insert = Prepare(c, tx, "INSERT INTO designations (name, sort_order, level, approved) VALUES ($n, $o, $l, 0)", "$n", "$o", "$l");
                for (int i = 0; i < samples.Length; i++)
                {
                    insert.Parameters[0].Value = samples[i].Name;
                    insert.Parameters[1].Value = i;
                    insert.Parameters[2].Value = samples[i].Level.ToString();
                    insert.ExecuteNonQuery();
                }
            }

            if (Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM manager_permissions", tx)) == 0)
            {
                using var insert = Prepare(c, tx, "INSERT INTO manager_permissions (permission_key, enabled) VALUES ($k, $e)", "$k", "$e");
                foreach (var (key, on) in Permissions.ManagerDefaults())
                {
                    insert.Parameters[0].Value = key;
                    insert.Parameters[1].Value = on ? 1 : 0;
                    insert.ExecuteNonQuery();
                }
            }

            if (Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM signup_rules", tx)) == 0)
            {
                using var insert = Prepare(c, tx,
                    "INSERT INTO signup_rules (id, require_admin_code, admin_code, ask_for_file_access) VALUES (1, 1, $c, 1)", "$c");
                insert.Parameters[0].Value = PasswordHasher.NewAdminCode();
                insert.ExecuteNonQuery();
            }

            if (Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM search_page_config", tx)) == 0)
            {
                var d = new SearchPageConfig();
                using var insert = Prepare(c, tx,
                    "INSERT INTO search_page_config (id, title, tagline, placeholder, summaries, location, quick_filters, recent, compact) VALUES (1, $t, $g, $p, 1, 1, 1, 1, 0)",
                    "$t", "$g", "$p");
                insert.Parameters[0].Value = d.Title;
                insert.Parameters[1].Value = d.Tagline;
                insert.Parameters[2].Value = d.Placeholder;
                insert.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    // ==================================================================
    // Users
    // ==================================================================

    public List<UserRecord> LoadUsers()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, full_name, email, password_hash, password_salt, role, designation_id, status, file_access, first_run, created_at, last_active_at FROM users ORDER BY id";
        using var r = cmd.ExecuteReader();
        var list = new List<UserRecord>();
        while (r.Read()) list.Add(ReadUser(r));
        return list;
    }

    public UserRecord? FindByEmail(string email)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, full_name, email, password_hash, password_salt, role, designation_id, status, file_access, first_run, created_at, last_active_at FROM users WHERE email = $e COLLATE NOCASE";
        cmd.Parameters.AddWithValue("$e", email);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadUser(r) : null;
    }

    public UserRecord? FindById(int id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, full_name, email, password_hash, password_salt, role, designation_id, status, file_access, first_run, created_at, last_active_at FROM users WHERE id = $i";
        cmd.Parameters.AddWithValue("$i", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadUser(r) : null;
    }

    private static UserRecord ReadUser(SqliteDataReader r) => new()
    {
        Id = r.GetInt32(0),
        FullName = r.GetString(1),
        Email = r.GetString(2),
        PasswordHash = (byte[])r[3],
        PasswordSalt = (byte[])r[4],
        Role = Enum.Parse<UserRole>(r.GetString(5)),
        DesignationId = r.IsDBNull(6) ? null : r.GetInt32(6),
        Status = Enum.Parse<UserStatus>(r.GetString(7)),
        FileAccess = Enum.Parse<FileAccessState>(r.GetString(8)),
        FirstRunPending = r.GetInt32(9) != 0,
        CreatedAt = new DateTime(r.GetInt64(10)),
        LastActiveAt = new DateTime(r.GetInt64(11)),
    };

    /// <summary>Saves a new account and fills in its Id. The email must be free.</summary>
    public void InsertUser(UserRecord u)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO users (full_name, email, password_hash, password_salt, role, designation_id, status, file_access, first_run, created_at, last_active_at)
                VALUES ($n, $e, $h, $s, $r, $d, $st, $fa, $fr, $c, $l);
                SELECT last_insert_rowid();
                """;
            BindUser(cmd, u);
            u.Id = Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    public void UpdateUser(UserRecord u)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                UPDATE users SET full_name = $n, email = $e, password_hash = $h, password_salt = $s, role = $r,
                    designation_id = $d, status = $st, file_access = $fa, first_run = $fr, created_at = $c, last_active_at = $l
                WHERE id = $id
                """;
            BindUser(cmd, u);
            cmd.Parameters.AddWithValue("$id", u.Id);
            cmd.ExecuteNonQuery();
        }
    }

    private static void BindUser(SqliteCommand cmd, UserRecord u)
    {
        cmd.Parameters.AddWithValue("$n", u.FullName);
        cmd.Parameters.AddWithValue("$e", u.Email);
        cmd.Parameters.AddWithValue("$h", u.PasswordHash);
        cmd.Parameters.AddWithValue("$s", u.PasswordSalt);
        cmd.Parameters.AddWithValue("$r", u.Role.ToString());
        cmd.Parameters.AddWithValue("$d", (object?)u.DesignationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$st", u.Status.ToString());
        cmd.Parameters.AddWithValue("$fa", u.FileAccess.ToString());
        cmd.Parameters.AddWithValue("$fr", u.FirstRunPending ? 1 : 0);
        cmd.Parameters.AddWithValue("$c", u.CreatedAt.Ticks);
        cmd.Parameters.AddWithValue("$l", u.LastActiveAt.Ticks);
    }

    public void DeleteUser(int id)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM users WHERE id = $i";
            cmd.Parameters.AddWithValue("$i", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void TouchLastActive(int id, DateTime when)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE users SET last_active_at = $t WHERE id = $i";
            cmd.Parameters.AddWithValue("$t", when.Ticks);
            cmd.Parameters.AddWithValue("$i", id);
            cmd.ExecuteNonQuery();
        }
    }

    // ==================================================================
    // Designations
    // ==================================================================

    public List<DesignationRecord> LoadDesignations()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, sort_order, level, approved FROM designations ORDER BY sort_order, id";
        using var r = cmd.ExecuteReader();
        var list = new List<DesignationRecord>();
        while (r.Read())
            list.Add(new DesignationRecord
            {
                Id = r.GetInt32(0),
                Name = r.GetString(1),
                SortOrder = r.GetInt32(2),
                AccessLevel = Enum.Parse<DesignationLevel>(r.GetString(3)),
                IsApproved = r.GetInt32(4) != 0,
            });
        return list;
    }

    public void InsertDesignation(DesignationRecord d)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO designations (name, sort_order, level, approved) VALUES ($n, $o, $l, $a); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$n", d.Name);
            cmd.Parameters.AddWithValue("$o", d.SortOrder);
            cmd.Parameters.AddWithValue("$l", d.AccessLevel.ToString());
            cmd.Parameters.AddWithValue("$a", d.IsApproved ? 1 : 0);
            d.Id = Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    public void UpdateDesignation(DesignationRecord d)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE designations SET name = $n, sort_order = $o, level = $l, approved = $a WHERE id = $i";
            cmd.Parameters.AddWithValue("$n", d.Name);
            cmd.Parameters.AddWithValue("$o", d.SortOrder);
            cmd.Parameters.AddWithValue("$l", d.AccessLevel.ToString());
            cmd.Parameters.AddWithValue("$a", d.IsApproved ? 1 : 0);
            cmd.Parameters.AddWithValue("$i", d.Id);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteDesignation(int id)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM designations WHERE id = $i";
            cmd.Parameters.AddWithValue("$i", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Writes a whole designation list in one transaction: Replace list and Move up both use it.</summary>
    public void ReplaceDesignations(IReadOnlyList<DesignationRecord> ordered)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var keep = ordered.Where(d => d.Id > 0).Select(d => d.Id).ToHashSet();
            using (var gone = c.CreateCommand())
            {
                gone.Transaction = tx;
                gone.CommandText = "SELECT id FROM designations";
                var remove = new List<int>();
                using (var r = gone.ExecuteReader())
                    while (r.Read())
                        if (!keep.Contains(r.GetInt32(0))) remove.Add(r.GetInt32(0));
                foreach (int id in remove)
                {
                    using var del = c.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM designations WHERE id = $i";
                    del.Parameters.AddWithValue("$i", id);
                    del.ExecuteNonQuery();
                }
            }
            // Park every kept row on a free sort order first, so the unique name index never clashes mid-way.
            Execute(c, "UPDATE designations SET sort_order = sort_order + 100000", tx);
            for (int i = 0; i < ordered.Count; i++)
            {
                DesignationRecord d = ordered[i];
                d.SortOrder = i;
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                if (d.Id > 0)
                {
                    cmd.CommandText = "UPDATE designations SET name = $n, sort_order = $o, level = $l, approved = $a WHERE id = $i";
                    cmd.Parameters.AddWithValue("$i", d.Id);
                }
                else
                {
                    cmd.CommandText = "INSERT INTO designations (name, sort_order, level, approved) VALUES ($n, $o, $l, $a); SELECT last_insert_rowid();";
                }
                cmd.Parameters.AddWithValue("$n", d.Name);
                cmd.Parameters.AddWithValue("$o", i);
                cmd.Parameters.AddWithValue("$l", d.AccessLevel.ToString());
                cmd.Parameters.AddWithValue("$a", d.IsApproved ? 1 : 0);
                if (d.Id > 0) cmd.ExecuteNonQuery();
                else d.Id = Convert.ToInt32(cmd.ExecuteScalar());
            }
            tx.Commit();
        }
    }

    // ==================================================================
    // Manager permissions, sign-up rules, search page
    // ==================================================================

    public Dictionary<string, bool> LoadManagerPermissions()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT permission_key, enabled FROM manager_permissions";
        using var r = cmd.ExecuteReader();
        var map = Permissions.ManagerDefaults();
        while (r.Read()) map[r.GetString(0)] = r.GetInt32(1) != 0;
        return map;
    }

    public void SaveManagerPermission(string key, bool enabled)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO manager_permissions (permission_key, enabled) VALUES ($k, $e) ON CONFLICT(permission_key) DO UPDATE SET enabled = excluded.enabled";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    public SignupRules LoadSignupRules()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT require_admin_code, admin_code, ask_for_file_access FROM signup_rules WHERE id = 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return new SignupRules { AdminCode = PasswordHasher.NewAdminCode() };
        return new SignupRules { RequireAdminCode = r.GetInt32(0) != 0, AdminCode = r.GetString(1), AskForFileAccess = r.GetInt32(2) != 0 };
    }

    public void SaveSignupRules(SignupRules rules)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO signup_rules (id, require_admin_code, admin_code, ask_for_file_access) VALUES (1, $r, $c, $a)
                ON CONFLICT(id) DO UPDATE SET require_admin_code = excluded.require_admin_code, admin_code = excluded.admin_code,
                    ask_for_file_access = excluded.ask_for_file_access
                """;
            cmd.Parameters.AddWithValue("$r", rules.RequireAdminCode ? 1 : 0);
            cmd.Parameters.AddWithValue("$c", rules.AdminCode);
            cmd.Parameters.AddWithValue("$a", rules.AskForFileAccess ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    public SearchPageConfig LoadSearchPage()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT title, tagline, placeholder, summaries, location, quick_filters, recent, compact FROM search_page_config WHERE id = 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return new SearchPageConfig();
        return new SearchPageConfig
        {
            Title = r.GetString(0),
            Tagline = r.GetString(1),
            Placeholder = r.GetString(2),
            ShowSummaries = r.GetInt32(3) != 0,
            ShowLocation = r.GetInt32(4) != 0,
            ShowQuickFilters = r.GetInt32(5) != 0,
            ShowRecentSearches = r.GetInt32(6) != 0,
            Compact = r.GetInt32(7) != 0,
        };
    }

    public void SaveSearchPage(SearchPageConfig p)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO search_page_config (id, title, tagline, placeholder, summaries, location, quick_filters, recent, compact)
                VALUES (1, $t, $g, $p, $s, $l, $q, $r, $c)
                ON CONFLICT(id) DO UPDATE SET title = excluded.title, tagline = excluded.tagline, placeholder = excluded.placeholder,
                    summaries = excluded.summaries, location = excluded.location, quick_filters = excluded.quick_filters,
                    recent = excluded.recent, compact = excluded.compact
                """;
            cmd.Parameters.AddWithValue("$t", p.Title);
            cmd.Parameters.AddWithValue("$g", p.Tagline);
            cmd.Parameters.AddWithValue("$p", p.Placeholder);
            cmd.Parameters.AddWithValue("$s", p.ShowSummaries ? 1 : 0);
            cmd.Parameters.AddWithValue("$l", p.ShowLocation ? 1 : 0);
            cmd.Parameters.AddWithValue("$q", p.ShowQuickFilters ? 1 : 0);
            cmd.Parameters.AddWithValue("$r", p.ShowRecentSearches ? 1 : 0);
            cmd.Parameters.AddWithValue("$c", p.Compact ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    // ==================================================================
    // Shared folders and recent searches
    // ==================================================================

    public List<FolderGrant> LoadGrants(int userId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT user_id, folder_path, granted_at FROM user_folder_grants WHERE user_id = $u ORDER BY granted_at";
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        var list = new List<FolderGrant>();
        while (r.Read()) list.Add(new FolderGrant(r.GetInt32(0), r.GetString(1), new DateTime(r.GetInt64(2))));
        return list;
    }

    public List<FolderGrant> LoadAllGrants()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT user_id, folder_path, granted_at FROM user_folder_grants ORDER BY user_id, granted_at";
        using var r = cmd.ExecuteReader();
        var list = new List<FolderGrant>();
        while (r.Read()) list.Add(new FolderGrant(r.GetInt32(0), r.GetString(1), new DateTime(r.GetInt64(2))));
        return list;
    }

    public void AddGrants(int userId, IEnumerable<string> paths)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using var cmd = Prepare(c, tx, "INSERT OR IGNORE INTO user_folder_grants (user_id, folder_path, granted_at) VALUES ($u, $p, $t)", "$u", "$p", "$t");
            long now = DateTime.Now.Ticks;
            foreach (string p in paths)
            {
                cmd.Parameters[0].Value = userId;
                cmd.Parameters[1].Value = p;
                cmd.Parameters[2].Value = now;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void RemoveGrant(int userId, string path)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM user_folder_grants WHERE user_id = $u AND folder_path = $p COLLATE NOCASE";
            cmd.Parameters.AddWithValue("$u", userId);
            cmd.Parameters.AddWithValue("$p", path);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>The newest 8 searches of one person, newest first.</summary>
    public List<string> LoadRecentSearches(int userId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT query FROM recent_searches WHERE user_id = $u ORDER BY searched_at DESC LIMIT 8";
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>Remembers one search and trims the person's list back to the newest 8.</summary>
    public void AddRecentSearch(int userId, string query)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO recent_searches (user_id, query, searched_at) VALUES ($u, $q, $t)
                    ON CONFLICT(user_id, query) DO UPDATE SET searched_at = excluded.searched_at
                    """;
                cmd.Parameters.AddWithValue("$u", userId);
                cmd.Parameters.AddWithValue("$q", query);
                cmd.Parameters.AddWithValue("$t", DateTime.Now.Ticks);
                cmd.ExecuteNonQuery();
            }
            using (var trim = c.CreateCommand())
            {
                trim.Transaction = tx;
                trim.CommandText = """
                    DELETE FROM recent_searches WHERE user_id = $u AND query NOT IN
                        (SELECT query FROM recent_searches WHERE user_id = $u ORDER BY searched_at DESC LIMIT 8)
                    """;
                trim.Parameters.AddWithValue("$u", userId);
                trim.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void ClearRecentSearches(int userId)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM recent_searches WHERE user_id = $u";
            cmd.Parameters.AddWithValue("$u", userId);
            cmd.ExecuteNonQuery();
        }
    }

    // ==================================================================
    // Remember me: the token itself is protected by SessionStore (DPAPI)
    // ==================================================================

    public (int UserId, byte[] Token)? LoadSession()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT user_id, token FROM sessions WHERE id = 1";
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt32(0), (byte[])r[1]) : null;
    }

    public void SaveSession(int userId, byte[] protectedToken)
    {
        lock (_writeLock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO sessions (id, user_id, token) VALUES (1, $u, $t)
                ON CONFLICT(id) DO UPDATE SET user_id = excluded.user_id, token = excluded.token
                """;
            cmd.Parameters.AddWithValue("$u", userId);
            cmd.Parameters.AddWithValue("$t", protectedToken);
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearSession()
    {
        lock (_writeLock)
        {
            using var c = Open();
            Execute(c, "DELETE FROM sessions");
        }
    }

    // ==================================================================

    private static void SetMeta(SqliteConnection c, string key, string value)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        object? result = cmd.ExecuteScalar();
        return result is DBNull ? null : result;
    }

    private static void Execute(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static SqliteCommand Prepare(SqliteConnection c, SqliteTransaction tx, string sql, params string[] names)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (string n in names) cmd.Parameters.Add(new SqliteParameter { ParameterName = n });
        cmd.Prepare();
        return cmd;
    }
}
