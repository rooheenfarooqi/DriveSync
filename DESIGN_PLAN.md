# DriveSync: design implementation plan

Source of truth: `design/drivesync.html` (tokens, markup, behaviour) and `design/DriveSync-UI-Design.pdf` (38 pages).
Target: the existing WPF app (.NET 8), rebuilt to the design, with every prototype fake replaced by the real thing.

## 1. What existed before this work

| Area | Before |
|---|---|
| UI framework | WPF, .NET 8 (`DriveSync.App`): one window with a file-type picker, folder picker, name box, results grid and a preview panel |
| Scanning | `FileScanner`: parallel walk of every fixed/removable drive, one worker per core over a shared folder stack |
| Index | `FileIndex`: `Dictionary<folderPath, FolderNode>`; every search walked all names with `Parallel.ForEach` + `Contains` (no token map) |
| Storage | `IndexStore`: SQLite at `%LOCALAPPDATA%\DriveSync\index.db`, `folders(id,path)` + `files(folder_id,name,size,modified)`, rewritten after every scan |
| Live updates | `IndexWatcher`: one `FileSystemWatcher` per drive; `IndexManager` rescanned everything every 30 min and on buffer overflow |
| Preview | `TextExtractor` (txt/md/csv/code, docx/pptx/xlsx via raw zip+xml, html) and `SummaryService` (frequency summary) |

## 2. Screens and states → code

| Screen / state (PDF page) | Implementation |
|---|---|
| Window shell: Mica, title bar with breadcrumb, status chip, 46-px caption buttons | `MainWindow` + `WindowChrome`, `Shell/Native.cs` (`MicaHelper`: DWM Mica backdrop, dark frame, rounded corners, solid fallback below Windows 11 22H2) |
| Collapsible navigation, accent pill, Live activity badge, indexing status card, Settings | `MainWindow` nav + `Controls/NavItem` |
| Home (p7), Home rebuilding (p8) | `Pages/HomePage` |
| Search ready state (p9), results + summary (p10), outline (p11), details (p12), code file (p13) | `Pages/SearchPage`, `Pages/PreviewPane`, `Core/Parsing` |
| Preview error: locked (p14), warning: size limit (p15) | `PreviewService` (sharing violations, Restart Manager names the app holding the lock) |
| Offline drive (p16), no results (p17), empty index (p18) | `SearchPage` states, infobars and Offline pills, driven by folder status and engine state |
| Filter dropdown (p19), context menu (p20), toast (p21) | `Controls/FluentMenu`, `Controls/DropDown`, `Shell/Overlays.cs` (`ToastHost`) |
| Indexed folders (p22), validation (p23), Add folder (p24), scanning (p25), remove confirm (p26) | `Pages/FoldersPage`, `Dialogs/AddFolderDialog`, `Dialogs/Dialogs.cs` (`ConfirmDialog`) |
| Live activity (p27) | `Pages/ActivityPage`, `Controls/Charts.cs` (`HourlyBars`) |
| Benchmarks (p28) | `Pages/BenchmarksPage`, `Core/Benchmarking/BenchmarkRunner`, `Controls/Charts.cs` (`LogLineChart`) |
| Settings (p29, p30), confirm clear (p31), keyboard shortcuts (p32) | `Pages/SettingsPage`, `ConfirmDialog`, `ShortcutsDialog` |
| First run (p33–36) | `Dialogs/OnboardingDialog` |
| Closed to tray (p37) | `Shell/TrayService` (WinForms `NotifyIcon`) + `Shell/TrayFlyout` |
| Narrow window (p38) | `MainWindow` breakpoints 1180 / 920 / 720 px; icon rail; preview as a sliding sheet |
| Design system (p3–5) | `Themes/Tokens.xaml` (every `:root` token), `Themes/Icons.xaml` (every SVG symbol, generated), `Themes/Controls.xaml` (all component states) |

Your existing "All drives" and Browse… folder scope is kept. The Folder filter offers All drives, every indexed folder and Browse…, and first-run setup offers All drives (pre-selected when an index from DriveSync 1 is found).

## 3. Architecture

**Core (`DriveSync.Core`)**

- `Indexing/IndexEngine`: struct-of-arrays file table.
  - Folders are numbered in depth-first order and files are stored folder by folder, so a folder plus everything below it is one contiguous range of folder ids and one of file ids.
  - Name tokens and folder-name tokens live in sorted arrays with posting lists, so prefix lookup is a binary search.
  - Queries are bitset ANDs plus range operations, and the top K results come from a heap.
  - Watcher changes go into a small delta (appended rows + tombstones) under a reader/writer lock. Full scans build a new engine off-thread and swap it in, replaying changes made meanwhile.
  - Close-match fallback: substring first, then letters in order close together.
- `Indexing/FileScanner`: the original parallel walker, plus per-folder options (subfolders, file types), exclusions, hidden/system handling, created time and live progress.
- `Indexing/IndexService`: indexed folders, one job at a time (add, rescan, refresh, rebuild, setup) through the Select → Index → Parse → Search stages with progress.
  - Watching: one watcher per folder; on buffer overflow only that folder is rescanned.
  - Schedule and devices: scheduled refresh, drive reconnect checks, battery-saver pause.
  - Storage: SQLite writes in batches.
  - Data: Live activity log, exclusions with Undo, folder removal with Undo, search history, lookup times.
- `Storage/IndexStore`: SQLite.
  - The index is a compact binary snapshot stored as 8 MB blobs, plus a journal of watcher changes written every 3 s and replayed at start-up.
  - The same database holds the folders, settings, exclusions, history, activity events and saved benchmark results.
- `Parsing`:
  - Formats: DOCX/PPTX/XLSX (DocumentFormat.OpenXml, streamed), PDF (PdfPig), ODT/ODS/ODP, HTML, RTF, Markdown, CSV/TSV, text and about 60 code extensions.
  - Outlines: real ones from Word heading styles, PDF bookmarks or large-font lines, slide titles, sheet names, Markdown/HTML headings, and code namespaces/types/members.
  - `ExtractiveSummarizer`: term frequency + position.
  - `FileLockInfo`: Windows Restart Manager.
  - `PreviewService`: on-demand parsing with a 200-entry cache and start-up warm-up.
- `Benchmarking/BenchmarkRunner`:
  - Collections of 2k/10k/50k/100k of the user's real files, timed both as indexed lookups and as a real directory walk.
  - Index build time and distinct tokens per collection.
  - Windows Search through `Search.CollatorDSO` OLE DB.

**App (`DriveSync.App`)**

- Theme: one shared resource dictionary set. Accent, transparency, reduce motion and compact rows apply live through `ThemeManager`.
- Motion: every animation goes through `Motion`, which turns it off for Reduce motion or the Windows animation setting. Durations are 180–280 ms with the `cubic-bezier(.2,.8,.2,1)` easing.
- Searching:
  - The query is debounced at 50 ms, the lookup runs on a background thread, and only the newest answer is shown.
  - Results use a lazy `IList` in a virtualizing, recycling `ListBox`, so 100,000+ rows scroll smoothly.
  - Watcher-driven refreshes keep the scroll position and selection.
- System integration: global hotkey via `RegisterHotKey`; Start with Windows via the HKCU Run key with `--background`; single instance (a second launch brings the window forward); real tray icon and flyout; close-to-tray.

## 4. Libraries added

| Package | Why |
|---|---|
| DocumentFormat.OpenXml 3.0.2 | DOCX, PPTX, XLSX text and headings |
| PdfPig 0.1.9 | PDF text, bookmarks, font sizes for headings |
| System.Data.OleDb 8.0.1 | Windows Search (SystemIndex) benchmark series |
| Windows Forms (framework) | `NotifyIcon` for the real tray icon |

## 5. Performance

All numbers are measured on this PC with the real saved index from DriveSync 1: 1,291,664 files in 729,548 folders. The queries are `report`, `lecture virtualization`, `index`, `lab 03`, `screenshot`, `dijkstra`, `main`, `readme`, `config json`, `invoice 2026`, `a` and `zzqx`; each value is the median of 9 runs in a Release build.

The PC's speed changed during the session, so each pair below was measured back to back under the same conditions.

**Run A** (machine at normal speed):

| | Before (substring scan) | After (token index) |
|---|---|---|
| Median lookup over the 12 queries | 53.6 ms | **4.7 ms** |
| Broadest query (`a`, 811k–972k matches) | 111.1 ms | **58.2 ms** |
| Extension-only filter (`.pdf`) | 49.9 ms | **3.7 ms** |
| Selective query (`screenshot`) | 58.7 ms | **0.08 ms** |
| Load the saved index at start-up | 4.8 s | not measured in this run |

**Run B** (machine about 2× slower; both versions measured again):

| | Before | After |
|---|---|---|
| Median lookup over the 12 queries | 100.1 ms | **9.0 ms** |
| Slowest query | 298.0 ms | **100.4 ms** |
| Extension-only filter (`.pdf`) | 66.0 ms | **7.1 ms** |
| Load the saved index at start-up (cold process) | 8.9 s | **6.1 s** (2.5 s read + 3.5 s build) |
| Full save of the index to SQLite | (one row per file) | **3.5 s** (snapshot; 33.4 s with one row per file) |

Notes:
- Queries with no exact match (`dijkstra`, `zzqx`) run the close-match fallback over every name. That is the slowest path, and it stays below the old engine's time for the same query.
- In the app, the median lookup time is shown on Home and the time of each search next to the result count.
- Benchmarks page, measured live on 10,000 of the user's files: indexed lookup 0.063 ms, directory walk 44 ms, Windows Search 56 ms.

## 6. Checklist: every PDF page and prototype interaction

✓ = built and checked in the running app (screenshot tour and/or by hand) or by the 25-test service suite. Notes where something differs.

| # | Item | Status |
|---|---|---|
| p2 | Search reachable from every screen (Ctrl K, global Alt Space); timing shown, not claimed | ✓ |
| p2 | Status in title bar, navigation card, tray and pipeline | ✓ |
| p3 | Colours and materials: wall, Mica (alpha .55–.97 slider), layers, strokes, text, accent + derived, semantic, 9 file-type hues | ✓ in `Tokens.xaml`. Note: WPF popups (menus, tooltips) can't blur what's behind them, so they use the design's acrylic colour (rgba(34,40,46,.92)) without the blur. Dialogs blur the page behind them, and the window uses real Mica |
| p4 | Type scale, 4-px spacing, radii, elevation 1–4, motion 180/220–280 ms | ✓. Note: Segoe UI Variable and Cascadia Code replace Sora/Figtree/JetBrains Mono, as requested. WPF text has no letter-spacing, so eyebrows and titles use normal tracking |
| p5 | Buttons: rest, hover, pressed (0.98 scale), disabled (40%), focus ring; Primary, Default, Ghost, Danger, icon | ✓ |
| p5 | Inputs: rest, focus (2-px accent bottom), error (2-px red + message) | ✓ |
| p5 | Toggle, checkbox, segmented control, slider | ✓ |
| p5 | Menus with tick, shortcut and danger item | ✓ |
| p5 | Pills (Watching, Paused, Scanning %, Drive not found), chips, kbd, timing pill | ✓ |
| p5 | Toast, warning infobar, nav item with accent pill and badge, result row (selected/hover/highlight) | ✓ |
| p6 | Flows: find a file; add a folder; stay current; recover from a reset; run in the background; first run | ✓ all six |
| p7 | Home: greeting + date, hero search (Enter), recent chips or tip, 4 stats (files + added this session, folders + drive warning, last refresh + live countdown, median lookup), Recently changed (click opens in Search), pipeline, Watched folders, Add folder, Refresh index | ✓ |
| p8 | Home while rebuilding: progress in title chip, nav card and pipeline (Running…/Done/Waiting) | ✓ |
| p9 | Search ready state: operator tips, recent searches, key hints | ✓ |
| p10 | Live results, highlight, New tags, count + timing pill, extractive summary | ✓ |
| p11 | Outline tab: real headings (H1–H3) | ✓ |
| p12 | Details tab: type, size + bytes, folder, location, modified, created, indexed, words + read time, index tokens | ✓ |
| p13 | Code file: structural overview, symbols outline (ns/type/fn) | ✓ |
| p14 | Locked file: names the app, Try again, "still open" toast | ✓ (real Restart Manager lookup) |
| p15 | Over the size limit: Summarize anyway, Change limit (jumps to the setting) | ✓ |
| p16 | Offline drive: banner with Check folders, Offline pills, preview "Drive isn't connected" with Check again, Open shows an error toast | ✓ (driven by real drive checks every 10 s) |
| p17 | No results: Remove filters, Search without operators, Index another folder, paused-folders note | ✓ |
| p18 | Empty index after Clear: explanation + Rebuild index | ✓ |
| p19 | Type / Folder / Modified / Sort dropdowns, Reset filters, sortable Modified/Size headers | ✓ (Folder adds Browse…) |
| p20 | Context menu + Shift F10/Menu key: Open, Show in folder, Copy path, Copy name, Summarize, Exclude this folder (Undo) | ✓ |
| p21 | Toasts: ok, info, warn, err; actions (Undo, Search it, Rebuild now, Open DriveSync); max 4; auto-dismiss; hover pauses | ✓ |
| p22 | Indexed folders table: status pills, files, last scan, Pause/Resume, Rescan, Remove; disconnected-drive banner + Check again; summary line; Pause watching; exclusions editor applied at once | ✓ |
| p23 | Add folder validation: empty, invalid, duplicate, already covered, drive not connected, whole-drive warning, nested folders merged | ✓ (plus "folder doesn't exist") |
| p24 | Add folder dialog: quick picks, Browse… (Windows folder picker), display name, Include subfolders, 8 type checkboxes, "pick at least one" | ✓ |
| p25 | Scanning: % pill + progress bar in the table, title chip, nav card; toast with "Search it" | ✓ |
| p26 | Remove confirmation naming what happens; Undo toast | ✓ |
| p27 | Live activity: real watcher events (Added/Modified/Renamed/Removed), filters, count, fresh-row animation, Watch for changes, Refresh now, index health (7 KPIs), 24-hour chart | ✓ |
| p28 | Benchmarks: real indexed vs directory-walk runs, log chart, table (indexed, full scan, Windows Search, × faster, build time, tokens), planned evaluation | ✓ Windows Search measured, so its row reads "Measured · see chart"; the others stay "Scheduled" |
| p29 | Settings general and indexing: Start with Windows, Keep running when closed, global shortcut (4 options), Detect changes instantly, Scheduled refresh, Largest file (1–500 MB validated), hidden files, battery saver | ✓ |
| p30 | Privacy and appearance: Offline badge, index location + Copy, Rebuild (confirm), Clear (confirm); 6 accents live, transparency live, reduce motion, compact rows; About (version, credits, Run setup, View shortcuts) | ✓ |
| p31 | Clear index confirmation with acknowledgement checkbox | ✓ |
| p32 | Keyboard shortcuts dialog | ✓ (also lists the global shortcut) |
| p33–36 | First run: Welcome / Choose folders (All drives, indexed, quick picks, any path, Browse…) / Build index (4 live stages, bar, file count, Continue in background) / Ready (Review folders, Start searching) | ✓; shown on first launch and from Settings |
| p37 | Close to tray: window hides, watching continues, balloon hint, flyout with status, files, last refresh, changes today, Open / Pause / Refresh now | ✓ (flyout adds a small Quit button so DriveSync can be exited) |
| p38 | Narrow window: icon rail (56 px), sliding preview sheet with close button, hidden columns | ✓ |
| — | Search-as-you-type 50 ms debounce; history after 1.4 s or Enter; arrow keys; Enter opens; Up from the first row returns to the box | ✓ |
| — | Ctrl K, /, Ctrl ,, ?, Alt 1–6, Ctrl Shift C, Shift F10, Esc (dialogs, menus, preview sheet); visible focus rings | ✓ |
| — | Double-click title bar maximizes; minimize/maximize/restore; maximized window fits the screen | ✓ |
| — | Scheduled refresh at the Settings interval; watcher overflow rescans only the affected folder; drive reconnect catches up | ✓ |
| — | Open (default app) and Show in folder (`explorer.exe /select`) really run | ✓ |
| — | Index survives restarts; start-up loads it instead of rescanning | ✓ |

**Replaced by the design:** the old "type any extension" picker is replaced by the design's Type groups plus the `ext:` operator (`ext:dart`, `ext:psd`…), which covers every extension.

**Start-up defaults (from the design):** Start with Windows is on and the global shortcut is Alt Space, which overrides the Windows window-menu shortcut while DriveSync runs. Both can be changed in Settings.

---

# Version 2: roles

Source of truth: `design/drivesync-v2.html.html` (behaviour, validation and wording — the JS section
"DriveSync prototype — accounts, roles and the user search page"; styling — the CSS sections
"accounts, roles, user search" and "management") and `design/DriveSync-UI-Design-v2.pdf.pdf`
(50 pages; implementation notes on pages 1–4).

Everything from version 1 stays. What is new decides **who sees what**.

## 7. New data tables (SQLite, schema version 4)

All new tables live in the same `%LOCALAPPDATA%\DriveSync\index.db`. They are **additive**: the
version-1 `EnsureSchema` drop-and-rebuild path only ever touched the index tables, so account data
is never lost when the index is rebuilt or cleared.

| Table | Columns | Code |
|---|---|---|
| `users` | Id, FullName, Email (unique, NOCASE), PasswordHash, PasswordSalt, Role, DesignationId, Status, FileAccess, FirstRunPending, CreatedAt, LastActiveAt | `UserRecord`, `AccountStore` |
| `designations` | Id, Name (unique, NOCASE), SortOrder, AccessLevel, IsApproved | `DesignationRecord` |
| `manager_permissions` | PermissionKey, Enabled | `AccountStore.LoadManagerPermissions` |
| `signup_rules` | one row: RequireAdminCode, AdminCode, AskForFileAccess | `SignupRules` |
| `user_folder_grants` | UserId, FolderPath, GrantedAt | `FolderGrant` |
| `recent_searches` | UserId, Query, SearchedAt (newest 8 per person) | `AccountStore.AddRecentSearch` |
| `search_page_config` | one row: Title, Tagline, Placeholder, ShowSummaries, ShowLocation, ShowQuickFilters, ShowRecentSearches, Compact | `SearchPageConfig` |
| session / remember-me | 32 random bytes protected with DPAPI (`ProtectedData`, `CurrentUser`) plus the user id | `SessionStore` |

Indexed-folder rows gain an `owner_user_id` column (null = organisation folder). That is what makes
the per-account visibility rule possible.

Seeds (`AccountStore.EnsureSeeded`): the five sample designations in order Employee (User),
Manager (Manager), Developer (User), HR (User), General Staff (User), all `IsApproved = false`;
manager permissions dashboard/folders/adv_search on, settings off, users_view on, users_manage off,
designations off; sign-up rules RequireAdminCode on with a generated `DS-XXXX-9999` code and
AskForFileAccess on; search page defaults from the prototype's `ACC.page` — title "DriveSync",
tagline "Find any file in a blink", placeholder "Search your files by name or folder", summaries,
location, quick filters and recent searches on, comfortable spacing.

Passwords: `PasswordHasher` — PBKDF2 (`Rfc2898DeriveBytes.Pbkdf2`, SHA-256, 210,000 iterations,
16-byte random salt per user, 32-byte key), compared with `CryptographicOperations.FixedTimeEquals`.
Plain passwords are never stored or logged. The prototype's example accounts are **not** shipped;
`#if DEBUG` seeds them so the two can be compared side by side.

First-admin bootstrap: when no admin account exists, signing up as Admin does not need the code.

## 8. Roles and permissions

`AccessLevel`: Admin (role = Admin) gives `Admin`; a User whose designation has
`AccessLevel = Manager` gives `Manager`; every other User gives `User`.

Permission keys and labels, exactly as on Access & roles:

| Group | Key | Label |
|---|---|---|
| Search | `search` | Search indexed files |
| Search | `open` | Open files and read summaries |
| Management | `dashboard` | See the dashboard and indexing status |
| Management | `folders` | Manage indexed folders |
| Management | `adv_search` | Use advanced search |
| Management | `settings` | Change system settings |
| People | `users_view` | View people |
| People | `users_manage` | Add, edit and disable people |
| People | `designations` | Manage designations |
| People | `access` | Change roles and permissions (admin only) |

Admin has everything; User has `search` and `open` only; Manager has those plus whatever is on in
`manager_permissions`. Turning on `users_manage` turns on `users_view`; turning off `users_view`
turns off `users_manage`. Enforced in `AccountService`: every method that reads or changes
management data calls `Require(perm)` and throws `PermissionDeniedException` when it is missing, so
hiding a screen is never the only guard. Navigation hides screens the account can't use, and
`Navigate` sends a person who opens one directly to `FirstAllowedPage()`. Changing a designation's
access level or a manager permission raises `AccessChanged`, which re-applies navigation for anyone
signed in straight away.

## 9. New screens and states → code

| Screen / state | PDF | Code |
|---|---|---|
| Sign in (brand panel, blinking caret, three feature rows, form) | 5 | `Pages/AuthPage.cs` |
| Sign in · empty email, bad format, empty password, wrong pair, turned-off account | 6 | `AuthPage.SubmitSignIn` |
| Sign up · User with designation | 7 | `AuthPage.BuildSignUp` |
| Sign up · Admin with admin code or info bar | 8 | `AuthPage.DrawRoleExtra` |
| Sign up · validation (name, email, in use, password rules, confirm, designation, code) | 9 | `AuthPage.SubmitSignUp` |
| Allow Access to Your Files (step 1 of 3) | 10 | `Dialogs/FileAccessFlow.cs` |
| Choose what DriveSync can read (step 2) | 11 | `FileAccessFlow.DrawPick` |
| Windows confirmation (step 3) — the real folder picker | 12 | `FileAccessFlow.RunWindowsConsent`, `Shell/FolderConsent.cs` |
| Access wasn't granted | 13 | `FileAccessFlow.DrawDenied` |
| You're all set | 14 | `FileAccessFlow.DrawGranted` |
| User search page · home state | 15 | `Pages/FindPage.cs` |
| Results | 16 | `FindPage.DrawResults` |
| Result summary (inline panel, keywords, read time) | 17 | `FindPage.DrawPreview` |
| Filters (Type, Date, Location, Sort, Clear filters, count) | 18 | `FindPage.DrawFilters` |
| No results, Search without filters | 19 | `FindPage.DrawResults` |
| Account menu (User) | 20 | `Shell/AccountMenu.cs` |
| File access dialog | 21 | `Dialogs/FileAccessDialog.cs` |
| Search page · folders not shared hint | 22 | `FindPage.BuildHint` |
| Search page · narrow window | 23 | `FindPage.OnBand` |
| Admin dashboard with Management group and account menu | 24 | `MainWindow` navigation |
| People | 25 | `Pages/PeoplePage.cs` |
| Add a person, Edit person, Reset password | 26 | `Dialogs/PersonDialog.cs` |
| Designations | 27 | `Pages/DesignationsPage.cs` |
| Replace with approved list | 28 | `Dialogs/ReplaceDesignationsDialog.cs` |
| Access and roles (three cards, matrix, sign-up rules) | 29 | `Pages/AccessPage.cs` |
| Settings · User search page with live mini preview | 30 | `SettingsPage` new section |
| Preview as user (banner, Back to admin) | 31 | `FindPage.PreviewMode` |
| Admin account menu | 32 | `AccountMenu` |
| Manager · read-only People | 33 | `PeoplePage` without `users_manage` |

## 10. File-access flow results

Granted saves the folders in `user_folder_grants`, adds them as owned indexed folders and scans them
in the background through the existing `IndexService`. Not Now sets `FileAccess = Skipped` and shows
the toast. A Windows refusal sets `Denied`. `FirstRunPending` is always cleared. Nothing is read or
indexed before consent. Removing a folder in the File access dialog deletes the grant and the owned
root, so its files leave that person's results at once.

## 11. Visibility rule and search speed

`SearchRequest` gains `OwnerUserId`. `IndexEngine` keeps a `_dirOwner` array beside `_dirRoot` (one
int per folder, filled at build time from the root's owner). The rule is a single array lookup
inside the existing `Accept(id)` predicate — `owner == 0 || owner == me` — one compare per
candidate, never a second pass. Lookup timing is unchanged.

## 12. What users never see

File and folder counts, indexing status or progress, storage and drive information, lookup timings,
benchmarks, the title-bar status chip, management navigation and settings. The tray flyout for a
User shows only "Running in the background" and "Open DriveSync".

## 13. Phases

data → auth → permission flow → user search page → People → Designations → Access and roles →
settings and preview → polish. Build, fix every error and warning, and re-check the existing screens
after each phase. Unit tests (`tests/DriveSync.Tests`) cover password hashing, the permission rules,
the last-admin rules, designation replacement and the visibility rule.

## 14. Version 2 checklist

Each item was checked against its PDF page and its prototype interaction. The new screens were rendered
with the screenshot tour (`DRIVESYNC_TOUR_ROLES=1`, see `Shell/RoleTour.cs`) and compared page by page;
the version-1 screens were re-rendered with the original tour after every phase.

### Every new PDF page

| Page | What it shows | Status |
|---|---|---|
| 01 | Cover | — |
| 02 | Overview: three kinds of account, the new-account flow, configurable designations, file access never assumed | ✓ all of it |
| 03 | New components: account-type cards, strength meter, user search box, quick chips, file-access hint, account block, role and status pills, search result, OS consent | ✓ every one, on the existing tokens |
| 04 | Implementation notes: real OS permission, PBKDF2 in SQLite, roles enforced in the service, per-user visibility, designations from configuration, what users never see | ✓ (see "Differences" for the MSIX line) |
| 05 | Sign in: brand panel, blinking caret, three feature rows, email, password with eye, Keep me signed in, Forgot password?, Create an account | ✓ |
| 06 | Sign in · wrong password: one combined message that never says which field was wrong | ✓ |
| 07 | Sign up · User with designation: the list comes from the Designations table, in its order | ✓ |
| 08 | Sign up · Admin: the admin code field | ✓ (the first admin gets the bootstrap info bar instead) |
| 09 | Sign up · validation: every field explains its own problem inline | ✓ name, email, in-use email, password rules, confirm, designation, admin code |
| 10 | Allow Access to Your Files: the message, the four explanation rows, Not Now / Allow Access, three step dots | ✓ |
| 11 | Choose folders: Documents, Desktop, Downloads, Pictures at their real paths, add another folder, the Windows note, "Continue with N folders" | ✓ |
| 12 | Windows confirmation | ✓ the real IFileOpenDialog folder picker, then a read check |
| 13 | Access not granted: Try again / Continue without access | ✓ (adds what to check when Windows itself refused) |
| 14 | Access granted: the approved folders, no file counts | ✓ |
| 15 | User search page: big logo and title, tagline, pill search box, quick chips, recent searches, the footer | ✓ |
| 16 | Results: location breadcrumb, highlighted name, date and one-line summary, Summary / Open / Show in folder | ✓ |
| 17 | Result summary: key sentences, keywords that search when clicked, read time, size, changed date | ✓ |
| 18 | Filters: Type, Date, Location, Sort, Clear filters, the result count | ✓ |
| 19 | No results, with Search without filters when filters are on | ✓ |
| 20 | Account menu for a User: File access, Keyboard shortcuts, Sign out | ✓ |
| 21 | File access: status pill, the shared folders, Remove access, Share another folder | ✓ |
| 22 | Search page · folders not shared: the reminder pill with Allow access | ✓ (its own wording for Denied) |
| 23 | Search page · narrow window | ✓ logo only, filters wrap, the body un-indents |
| 24 | Admin dashboard with the Management group and the account menu | ✓ everything from version 1 unchanged |
| 25 | People: person, designation, access level, file access, last active, status, actions | ✓ |
| 26 | Add a person: temporary password with Copy | ✓ plus Edit with Reset password |
| 27 | Designations: Sample pill, access level dropdown, people count, Move up / Rename / Delete, Add a designation | ✓ |
| 28 | Replace with approved list | ✓ ids kept, all approved, designations in use kept |
| 29 | Access & roles: three cards, the matrix, sign-up rules | ✓ |
| 30 | Settings · user search page with the live preview | ✓ |
| 31 | Preview as user: the banner and Back to admin | ✓ |
| 32 | Admin account menu | ✓ adds the preview and Settings (a menu is a popup, so the tour renders it on its own) |
| 33 | Manager · read-only People | ✓ info bar, no Add person, no actions column |
| 34–50 | Every version-1 screen | ✓ unchanged; re-checked with the screenshot tour after each phase |

### Every new prototype interaction

| Interaction | Status |
|---|---|
| Sign in validation: empty email, bad format, empty password, wrong pair, turned-off account | ✓ wording copied word for word |
| Forgot password? shows the info bar | ✓ |
| Keep me signed in survives a restart; signing out deletes the token | ✓ DPAPI, `SessionStore` |
| Sign up: strength meter and its three hints, arrow keys between the account-type cards | ✓ |
| Designation dropdown appears for User, admin code for Admin, info bar when no code is required | ✓ |
| First admin needs no code | ✓ |
| New account: FileAccess Pending, FirstRunPending, "Account created" toast, then the flow | ✓ |
| The first-run dialog ignores clicks outside; Esc means Not Now | ✓ |
| Not Now → Skipped plus its toast; Windows refusal → Denied; FirstRunPending always cleared | ✓ |
| Granted folders are saved and indexed in the background, tagged with the owner | ✓ |
| Remove access takes a folder's files out of that person's results at once | ✓ |
| Quick filter chips toggle the type filter | ✓ |
| Search as you type, ~60 ms debounce | ✓ |
| Recent searches: on Enter, and 1.5 s after results settle; newest 8; only when the setting is on | ✓ |
| 10 results, then More results | ✓ |
| Close-match notice, no results, search unavailable | ✓ |
| Summary panel messages for locked, offline, image, unsupported and oversized files | ✓ none mentions settings or limits |
| Keywords search when clicked | ✓ |
| Clicking the small logo returns to the home state | ✓ |
| Users never see counts, indexing status, storage, drives, timings, benchmarks, the status chip, management or settings | ✓ |
| Tray flyout for a User: "Running in the background" and "Open DriveSync" only | ✓ |
| User keyboard: Ctrl+K, /, ?, Esc | ✓ |
| Alt+1–9 steps through the pages the account may open | ✓ |
| Management heading becomes a divider line when the rail is collapsed | ✓ |
| A different person signing in never inherits the last one's query, filters or open summaries | ✓ |
| People: search by name, email or designation; All / Admins / Managers / Users with counts | ✓ |
| Turning off or deleting your own account is disabled | ✓ |
| DriveSync always keeps one active admin: demote, turn off and delete are all blocked | ✓ with the prototype's messages, and enforced in the service |
| Delete asks, removes the person's shared folders, and offers Undo for ~7 s | ✓ |
| Designation access level applies at once, with the "N people are affected" toast | ✓ |
| Rename requires a unique name and carries the Officially approved tick | ✓ |
| Delete is blocked while in use (with Open People) and for the last designation; otherwise Undo | ✓ |
| New designations reach the sign-up form straight away, in order | ✓ |
| Replace list: trailing `*` is manager access, ids kept, all approved, in-use kept, the toast names them | ✓ |
| Access & roles: live counts, the Manager card lists the manager designations | ✓ |
| Admin column locked on, User column fixed, Manager editable except the search and admin-only rows | ✓ |
| users_manage on turns on users_view; users_view off turns off users_manage | ✓ |
| Require a code: the read-only field, Copy, New code (the old one stops working) | ✓ |
| Ask new accounts for file access | ✓ |
| Settings → User search page: three fields with a live mini preview, four switches, spacing, Preview | ✓ |
| Every search-page setting changes the user page immediately | ✓ |
| Preview the user search page, and Back to admin | ✓ |

### Audit pass

A second pass compared the prototype's new JavaScript line by line with the implementation, and the
screenshot tour's output with the PDF page by page. Two gaps were found and closed:

1. **The search bar did not stay put.** `.preview-banner` and `.find-bar` are `position: sticky` in
   the design, so they stay at the top while results scroll under them. They were inside the scroller;
   they now sit in their own rows above it.
2. **The status chip navigated when it should not.** The prototype's chip is
   `() => { if (canView('activity')) go('activity'); }`; it now does nothing for an account that may
   not open Live activity, instead of redirecting elsewhere.

The pass also proved the wiring behind the screens rather than their looks: `WorkflowTests` covers the
admin code (including that a new code stops the old one working), the sign-up rules, manager
permissions across a restart, every search-page setting, recent searches with the setting off,
the remembered session in all four of its states, the first screen each access level lands on, and the
three endings of the file-access flow. `SharedFolderTests` runs the real `IndexService` end to end:
a folder someone approves is indexed under their account, only they see its files, removing it takes
them out again, deleting the account takes its folders with it, and all of it survives a restart.
The tour also flips every user-page setting and captures the result, so the settings are shown to
drive the page rather than merely to exist.

Nothing in the indexing core changed shape: every line the diff removes from `IndexEngine`,
`IndexService` and `IndexStore` comes back as the same line with the owner parameter or column added.
No scoring rule, tokeniser, bitset operation or scan path was touched.

### Differences, and why

1. **The prototype's example accounts are not shipped.** `sara.khan@example.org` and the rest have a password
   written down in the design, so a release ships none of them. They are seeded only in a DEBUG build
   started with `DRIVESYNC_DEMO_ACCOUNTS=1`, and the sign-in "try an example account" chips and the
   People footnote about them appear only there. A normal first run starts empty, with the
   first-admin bootstrap — which is what a real installation does.
2. **Step 3 is the real Windows folder picker**, not the prototype's drawn Windows dialog, as pages 4
   and 12 require. Each approved folder is then read once, so a folder Windows will not let DriveSync
   read ends in "Access wasn't granted" rather than appearing to work.
3. **No MSIX capability declaration.** DriveSync installs through Velopack, not as a packaged (MSIX)
   app, so there is no `AppxManifest.xml` to put `broadFileSystemAccess` in. The case the capability
   exists for — Windows refusing a folder because the File system privacy setting is off — is handled:
   `FolderConsent.CanRead` catches it and the flow says which setting to check. If DriveSync is ever
   packaged, add `<rescap:Capability Name="broadFileSystemAccess" />` to the manifest; nothing else
   changes.
4. **The visibility rule covers the advanced search page too.** The prototype filters only the user
   search page, but the rule as specified is that *everyone* sees organisation folders plus their own
   and never another person's private folders, so `SearchPage` passes the same `OwnerUserId`.
5. **Alt+1–9 follows the allowed pages,** not fixed positions, so the numbers always match what the
   rail is actually showing.
