using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DriveSync.App.Controls;
using DriveSync.App.Dialogs;
using DriveSync.App.Pages;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App;

/// <summary>Window width bands from the design's responsive rules.</summary>
public enum LayoutBand { Wide, Medium, Narrow, Tiny } // ≥1180, 920–1180, 720–920, <720

/// <summary>
/// The DriveSync window: Mica surface, custom title bar with breadcrumb and live status chip, collapsible
/// navigation with the indexing card, the six pages, dialogs and toasts. Keyboard shortcuts, tray and
/// the global hotkey are wired here.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly Dictionary<string, string> PageTitles = new()
    {
        ["home"] = "Home", ["search"] = "Search", ["folders"] = "Indexed folders",
        ["activity"] = "Live activity", ["benchmarks"] = "Benchmarks",
        ["users"] = "People", ["designations"] = "Designations", ["access"] = "Access & roles",
        ["preferences"] = "Settings",
    };

    private readonly Dictionary<string, FrameworkElement> _pages = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly HotkeyService _hotkey = new();
    private TrayService? _tray;
    private bool _quitting;
    private bool _trayHintShown;
    private int _unseen;
    private bool _navCollapsed;
    private AuthPage? _auth;
    private FindPage? _find;

    /// <summary>Which account the user search page was last built for, so one person's query, filters
    /// and open summaries never carry over to the next.</summary>
    private int _findUserId;

    public ToastHost Toasts { get; }
    public DialogHost Dialogs { get; }
    public string CurrentPage { get; private set; } = "";
    public LayoutBand Band { get; private set; } = LayoutBand.Wide;

    /// <summary>Raised when the window crosses a responsive breakpoint.</summary>
    public event Action<LayoutBand>? BandChanged;

    public MainWindow()
    {
        InitializeComponent();
        Toasts = new ToastHost(ToastPanel);
        Dialogs = new DialogHost(DialogLayer, DialogSurface, ShellGrid);

        IndexService s = App.Service;
        // Like the prototype: min(1440, screen − 48) × min(880, screen − 48).
        Rect work = SystemParameters.WorkArea;
        Width = Math.Clamp(s.Settings.WindowWidth, MinWidth, Math.Max(MinWidth, Math.Min(1440, work.Width - 48)));
        Height = Math.Clamp(s.Settings.WindowHeight, MinHeight, Math.Max(MinHeight, Math.Min(880, work.Height - 48)));
        _navCollapsed = s.Settings.NavCollapsed;

        s.StatusChanged += () => Dispatcher.BeginInvoke(UpdateChrome);
        s.FoldersChanged += () => Dispatcher.BeginInvoke(() => { UpdateChrome(); CurrentPageObject?.OnDataChanged(); });
        s.IndexChanged += () => Dispatcher.BeginInvoke(() => { UpdateChrome(); CurrentPageObject?.OnDataChanged(); });
        s.ActivityAdded += ev => Dispatcher.BeginInvoke(() => OnActivity(ev));
        s.Notify += n => Dispatcher.BeginInvoke(() => Toasts.Show(n));

        AccountService accounts = App.Accounts;
        accounts.AccessChanged += () => Dispatcher.BeginInvoke(ReapplyAccess);
        accounts.SessionChanged += () => Dispatcher.BeginInvoke(UpdateAccountButton);
        accounts.SearchPageChanged += () => Dispatcher.BeginInvoke(() => _find?.Refresh());
        accounts.GrantsChanged += _ => Dispatcher.BeginInvoke(() => _find?.Refresh());

        _tick.Tick += (_, _) =>
        {
            UpdateChrome();
            CurrentPageObject?.OnTick();
        };
        SourceInitialized += OnSourceInitialized;
        StateChanged += (_, _) => OnStateChanged();
        SizeChanged += (_, _) => OnSize();
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewTextInput += OnPreviewTextInput;
        ThemeManager.Changed += () => Dispatcher.BeginInvoke(UpdateChrome);
    }

    public FrameworkElement? FindPage(string key) => _pages.TryGetValue(key, out FrameworkElement? p) ? p : null;

    // ==================================================================
    // The three shells: sign in, the user search page, the full window
    // ==================================================================

    /// <summary>Shows whichever shell the signed-in account belongs in, and routes inside it.</summary>
    public void ApplyMode()
    {
        ShellMode mode = Session.Mode;
        // The title bar stays; only the body below it changes.
        StaffBody.Visibility = mode == ShellMode.Staff ? Visibility.Visible : Visibility.Collapsed;
        AuthHost.Visibility = mode == ShellMode.Auth ? Visibility.Visible : Visibility.Collapsed;
        FindHost.Visibility = mode == ShellMode.User ? Visibility.Visible : Visibility.Collapsed;

        // A User never sees the indexing status chip; neither does a manager without the dashboard.
        StatusChip.Visibility = mode == ShellMode.Staff && Session.Can(Permissions.Dashboard) && Band != LayoutBand.Tiny
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateAccountButton();

        switch (mode)
        {
            case ShellMode.Auth:
                ShowAuth();
                break;
            case ShellMode.User:
                ShowFind();
                break;
            default:
                ApplyNavPermissions();
                if (CurrentPage.Length == 0 || !Session.CanView(CurrentPage)) Navigate(Session.FirstAllowedPage);
                else { CrumbText.Text = PageTitles[CurrentPage]; Crumb.Visibility = Band == LayoutBand.Tiny ? Visibility.Collapsed : Visibility.Visible; }
                break;
        }
    }

    /// <summary>Re-applies what the signed-in account may see. Called whenever a permission changes.</summary>
    public void ReapplyAccess()
    {
        if (Session.Mode != ShellMode.Staff) { ApplyMode(); return; }
        ApplyNavPermissions();
        if (CurrentPage.Length > 0 && !Session.CanView(CurrentPage))
        {
            // The page they are on is no longer allowed: move them to the first one that is.
            Navigate(Session.FirstAllowedPage);
            Toasts.Show(new Notice(NoticeKind.Info, "Your access changed", "You've been moved to a screen you can still open.", Milliseconds: 4000));
        }
        UpdateChrome();
        UpdateAccountButton();
    }

    private void ApplyNavPermissions()
    {
        foreach (NavItem item in NavItems.Children.OfType<NavItem>().Append(NavSettings))
            item.Visibility = Session.CanView((string)item.Tag) ? Visibility.Visible : Visibility.Collapsed;
        NavManagement.Visibility = new[] { "users", "designations", "access" }.Any(Session.CanView)
            ? Visibility.Visible : Visibility.Collapsed;
        Mini.Visibility = Session.Can(Permissions.Dashboard) && Band != LayoutBand.Tiny ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowAuth()
    {
        if (_auth == null)
        {
            _auth = new AuthPage();
            _auth.CrumbChanged += () => CrumbText.Text = _auth!.Crumb;
            _auth.OnBand(Band);
            AuthHost.Children.Add(_auth);
            _auth.ShowSignIn();
        }
        // The sign-in screen has no navigation, status chip or account button.
        CrumbText.Text = _auth.Crumb;
        Crumb.Visibility = Band == LayoutBand.Tiny ? Visibility.Collapsed : Visibility.Visible;
        Motion.Enter(_auth);
    }

    private void ShowFind()
    {
        if (_find == null)
        {
            _find = new FindPage();
            _find.OnBand(Band);
            FindHost.Children.Add(_find);
        }
        int me = Session.Me?.Id ?? 0;
        if (me != _findUserId)
        {
            _find.Reset();
            _findUserId = me;
        }
        // A User's title bar carries no breadcrumb: the page is the whole app.
        Crumb.Visibility = Visibility.Collapsed;
        _find.Refresh();
        Motion.Enter(_find);
        _find.FocusSearch();
    }

    /// <summary>Called by the search-page settings and the file-access dialogs.</summary>
    public void RefreshUserSearchPage() => _find?.Refresh();

    /// <summary>Signed in: route by access level and show the welcome toast or start the file-access flow.</summary>
    public void AfterSignIn(UserRecord user, bool justCreated)
    {
        _find?.Reset();
        if (justCreated)
            Toasts.Show(new Notice(NoticeKind.Ok, "Account created", $"Signed in as {user.FullName}.", Milliseconds: 2600));

        // A new account, or one an admin made, is asked for file access before anything else.
        if (user.FirstRunPending && App.Accounts.Signup.AskForFileAccess)
        {
            ApplyMode();
            FileAccessFlow.Start(user, firstRun: true);
            return;
        }
        EnterApp();
        if (!justCreated)
            Toasts.Show(new Notice(NoticeKind.Ok, $"Welcome back, {user.FirstName}", Milliseconds: 2400));
    }

    /// <summary>Lands on the first screen this account may open (the search page for a User).</summary>
    public void EnterApp()
    {
        App.Accounts.SetPreviewUserPage(false);
        CurrentPage = Session.Mode == ShellMode.Staff ? "" : CurrentPage;
        ApplyMode();
    }

    public void SignOut()
    {
        App.Accounts.SignOut();
        _find?.Reset();
        _findUserId = 0;
        _pages.Clear();
        PageHost.Children.Clear();
        CurrentPage = "";
        _auth?.ShowSignIn();
        ApplyMode();
        Toasts.Show(new Notice(NoticeKind.Info, "Signed out", Milliseconds: 2200));
    }

    public void PreviewUserPage()
    {
        App.Accounts.SetPreviewUserPage(true);
        _find?.Reset();
        ApplyMode();
    }

    public void StopPreviewingUserPage()
    {
        App.Accounts.SetPreviewUserPage(false);
        ApplyMode();
    }

    private void Account_Click(object sender, RoutedEventArgs e) => AccountMenu.Show(AccountButton);

    // ---- hooks used only by the screenshot tour (see Shell/RoleTour.cs) ----

    internal void ShowSignUpForTour() => _auth?.ShowSignUp();
    internal void PickSignUpRoleForTour(UserRole role) => _auth?.PickRoleForTour(role);
    internal void SubmitSignUpForTour() => _auth?.SubmitForTour();
    internal void SetFindQueryForTour(string query) => _find?.SetQueryForTour(query);
    internal void OpenFirstSummaryForTour() => _find?.OpenFirstSummaryForTour();
    internal void OpenAccountMenuForTour() => AccountMenu.Show(AccountButton);

    internal void CollapseNavForTour(bool collapsed)
    {
        _navCollapsed = collapsed;
        ApplyNavWidth(animate: false);
    }
    internal void FillSignInForTour(string email, string password) => _auth?.FillSignInForTour(email, password);
    internal void ShowAccessStepForTour(string step) => FileAccessFlow.ShowStepForTour(step);

    internal void ClickDialogButtonForTour(string label)
    {
        if (FindButton(DialogSurface, label) is { } button) button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static System.Windows.Controls.Button? FindButton(DependencyObject root, string label)
    {
        if (root is System.Windows.Controls.Button b && Equals(b.Content, label)) return b;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindButton(System.Windows.Media.VisualTreeHelper.GetChild(root, i), label) is { } found) return found;
        return null;
    }

    internal void ScrollSettingsToForTour(string section)
    {
        if (_pages.TryGetValue("preferences", out FrameworkElement? page) && page is SettingsPage settings)
            settings.ScrollToForTour(section);
    }

    private void UpdateAccountButton()
    {
        UserRecord? me = Session.Me;
        AccountButton.Visibility = me == null ? Visibility.Collapsed : Visibility.Visible;
        if (me == null) return;
        AccountAvatar.Initials = me.Initials;
        AccountAvatar.Email = me.Email;
        AccountName.Text = me.FirstName;
        AccountName.Visibility = Band == LayoutBand.Tiny ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Automation.AutomationProperties.SetName(AccountButton, $"Account menu for {me.FullName}");
    }

    private IPage? CurrentPageObject => _pages.TryGetValue(CurrentPage, out FrameworkElement? p) ? p as IPage : null;

    // ==================================================================
    // Start-up
    // ==================================================================

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ThemeManager.BackdropActive = MicaHelper.Apply(this);
        ThemeManager.SetGlass(App.Service.Settings.Glass);
        _hotkey.Attach(this);
        _hotkey.Pressed += OnHotkey;
        if (App.Service.Settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    /// <summary>Called once the saved index has loaded.</summary>
    public void OnServiceReady()
    {
        IndexService s = App.Service;
        if (!ScreenshotTour.Active) _tray = new TrayService();
        if (!ScreenshotTour.Active) ApplyHotkey(s.Settings.Hotkey, announce: false);
        if (App.SandboxFolder == null) StartupRegistration.Apply(s.Settings.StartWithWindows);
        _tick.Start();
        UpdateChrome();
        CurrentPageObject?.OnDataChanged();
        Task.Run(Core.Parsing.PreviewService.WarmUp);
        Updater.Start();
        if (!s.Settings.Onboarded && !ScreenshotTour.Active && Session.Mode == ShellMode.Staff && Session.Can(Permissions.Folders))
            Dispatcher.BeginInvoke(() => OnboardingDialog.Show(firstRun: true), DispatcherPriority.Background);
    }

    /// <summary>
    /// Once the saved index is in memory, folders people shared that aren't indexed yet are picked up
    /// and scanned in the background, so a grant always matches an indexed folder after a restart.
    /// </summary>
    public void AfterIndexReady()
    {
        // A remembered session whose account never answered the file-access question is asked now.
        if (Session.Me is { FirstRunPending: true } pending && App.Accounts.Signup.AskForFileAccess && !ScreenshotTour.Active)
            Dispatcher.BeginInvoke(() => FileAccessFlow.Start(pending, firstRun: true), DispatcherPriority.Background);

        var known = App.Service.Folders.ToDictionary(f => f.Path, f => f, StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<int, FolderGrant> byUser in App.Accounts.AllGrants().GroupBy(g => g.UserId))
        {
            var missing = byUser.Where(g => !known.ContainsKey(g.FolderPath)).Select(g => g.FolderPath).ToList();
            if (missing.Count == 0) continue;
            UserRecord? owner = App.Accounts.Users.FirstOrDefault(u => u.Id == byUser.Key);
            if (owner == null) continue;
            App.Service.AddSharedFolders(owner.Id, owner.FirstName, missing);
        }
        if (Session.Mode == ShellMode.User) _find?.Refresh();
    }

    public bool ApplyHotkey(string combo, bool announce)
    {
        bool ok = _hotkey.Register(combo);
        if (!ok && combo != "off")
            Toasts.Show(new Notice(NoticeKind.Warn, "Shortcut not available", $"{combo.Replace("+", " + ")} is already used by another app. Pick a different one in Settings."));
        else if (announce)
            Toasts.Show(new Notice(NoticeKind.Ok, combo == "off" ? "Shortcut turned off" : "Shortcut updated",
                combo == "off" ? "" : $"Press {combo.Replace("+", " + ")} to open search.", Milliseconds: 2600));
        return ok;
    }

    // ==================================================================
    // Navigation
    // ==================================================================

    public void Navigate(string page, bool focusSearch = false)
    {
        if (Session.Mode != ShellMode.Staff) { ApplyMode(); return; }
        if (!PageTitles.ContainsKey(page)) page = "home";
        // Opening a screen this account can't use sends them to the first one they can.
        if (!Session.CanView(page)) page = Session.FirstAllowedPage;
        if (!PageTitles.ContainsKey(page)) { ApplyMode(); return; }
        bool changed = CurrentPage != page;
        if (!_pages.TryGetValue(page, out FrameworkElement? view))
        {
            view = page switch
            {
                "search" => new SearchPage(),
                "folders" => new FoldersPage(),
                "activity" => new ActivityPage(),
                "benchmarks" => new BenchmarksPage(),
                "users" => new PeoplePage(),
                "designations" => new DesignationsPage(),
                "access" => new AccessPage(),
                "preferences" => new SettingsPage(),
                _ => new HomePage(),
            };
            _pages[page] = view;
            PageHost.Children.Add(view);
            if (view is IPage p0) p0.OnBand(Band);
        }
        foreach (var (key, el) in _pages)
            el.Visibility = key == page ? Visibility.Visible : Visibility.Collapsed;
        foreach (NavItem item in NavItems.Children.OfType<NavItem>().Append(NavSettings))
            item.IsCurrent = (string)item.Tag == page;
        CrumbText.Text = PageTitles[page];
        CurrentPage = page;
        if (page == "activity") _unseen = 0;
        if (changed)
        {
            Motion.Enter(view);
            ((IPage)view).OnShown();
        }
        UpdateChrome();
        if (focusSearch && view is SearchPage search)
            Dispatcher.BeginInvoke(search.FocusQuery, DispatcherPriority.Input);
    }

    public SearchPage SearchPage
    {
        get
        {
            if (!_pages.ContainsKey("search")) { string current = CurrentPage; Navigate("search"); if (current.Length > 0) Navigate(current); }
            return (SearchPage)_pages["search"];
        }
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        string page = (string)((FrameworkElement)sender).Tag;
        Navigate(page, focusSearch: page == "search");
    }

    private void StatusChip_Click(object sender, RoutedEventArgs e)
    {
        // The chip only shows for an account that may see the dashboard, and only opens what it may open.
        if (Session.CanView("activity")) Navigate("activity");
    }

    private void Burger_Click(object sender, RoutedEventArgs e)
    {
        _navCollapsed = !_navCollapsed;
        App.Service.UpdateSettings(s => s.NavCollapsed = _navCollapsed);
        ApplyNavWidth(animate: true);
    }

    private void ApplyNavWidth(bool animate)
    {
        bool tiny = Band == LayoutBand.Tiny;
        bool collapsed = _navCollapsed || tiny;
        double width = tiny ? 56 : _navCollapsed ? 60 : 236;
        if (animate) Motion.To(NavHost, WidthProperty, width, 250);
        else { NavHost.BeginAnimation(WidthProperty, null); NavHost.Width = width; }
        foreach (NavItem item in NavItems.Children.OfType<NavItem>().Append(NavSettings))
        {
            item.Collapsed = collapsed;
            item.Margin = new Thickness(0, 0, 0, item == NavSettings ? 0 : 2);
        }
        NavManagement.Collapsed = collapsed;
        Motion.To(Mini, OpacityProperty, collapsed ? 0 : 1, 200);
        Mini.IsHitTestVisible = !collapsed;
        Mini.Visibility = tiny || !Session.Can(Permissions.Dashboard) ? Visibility.Collapsed : Visibility.Visible;
        string label = _navCollapsed ? "Expand navigation" : "Collapse navigation";
        Burger.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(Burger, label);
    }

    // ==================================================================
    // Live status: title-bar chip, navigation card, badge, tray
    // ==================================================================

    public void UpdateChrome()
    {
        // Indexing status is for admins and managers only; a User's window shows none of it.
        if (Session.Mode != ShellMode.Staff || !Session.Can(Permissions.Dashboard))
        {
            _tray?.SetStatus(Session.Mode == ShellMode.Staff ? App.Service.StatusText : "Running in the background");
            return;
        }
        IndexService s = App.Service;
        JobInfo? job = s.Job;
        string text = s.StatusText;
        StatusText.Text = text;
        StatusDot.State = s.StatusDot;
        _tray?.SetStatus(text);

        if (job != null)
        {
            MiniDot.State = "busy";
            MiniTitle.Text = job.Label;
            MiniPct.Text = job.Percent + "%";
            MiniSub.Visibility = Visibility.Collapsed;
            MiniBar.Visibility = Visibility.Visible;
            MiniBar.Value = job.Progress;
        }
        else
        {
            MiniPct.Text = "";
            MiniBar.Visibility = Visibility.Collapsed;
            MiniSub.Visibility = Visibility.Visible;
            if (!s.IsLoaded)
            {
                MiniDot.State = "busy";
                MiniTitle.Text = "Loading index";
                MiniSub.Text = "Reading the saved index…";
            }
            else if (s.IsCleared)
            {
                MiniDot.State = "warn";
                MiniTitle.Text = "Index is empty";
                MiniSub.Text = "Rebuild it from Settings";
            }
            else
            {
                bool live = s.Watching && !s.BatteryPaused;
                MiniDot.State = live ? "live" : "warn";
                MiniTitle.Text = live ? "Up to date" : s.BatteryPaused ? "Paused on battery saver" : "Watching paused";
                MiniSub.Text = s.LastRefresh == DateTime.MinValue ? "Not refreshed yet" : "Refreshed " + Fmt.Rel(s.LastRefresh);
            }
        }
        NavActivity.Badge = _unseen == 0 || CurrentPage == "activity" ? "" : _unseen > 99 ? "99+" : _unseen.ToString();
    }

    private void OnActivity(ActivityEvent ev)
    {
        if (CurrentPage != "activity") _unseen++;
        UpdateChrome();
        foreach (FrameworkElement page in _pages.Values)
            if (page is IActivityListener l) l.OnActivity(ev);
    }

    // ==================================================================
    // Keyboard
    // ==================================================================

    private bool Typing => Keyboard.FocusedElement is TextBox;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Dialogs.IsOpen || FluentMenu.IsOpen) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys mods = Keyboard.Modifiers;

        // The sign-in screen has no shortcuts of its own.
        if (Session.Mode == ShellMode.Auth) return;

        // A User only gets Ctrl+K / "/" to reach the search box, ? for the shortcut list and Esc.
        if (Session.Mode == ShellMode.User)
        {
            if (mods == ModifierKeys.Control && key == Key.K)
            {
                Restore();
                _find?.FocusSearch();
                e.Handled = true;
            }
            return;
        }

        if (mods == ModifierKeys.Control && key == Key.K)
        {
            Navigate("search", focusSearch: true);
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && key == Key.OemComma)
        {
            if (Session.CanView("preferences")) Navigate("preferences");
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Alt && key >= Key.D1 && key <= Key.D9)
        {
            // Alt+1–9 steps through the pages this account is allowed to see, in rail order.
            IReadOnlyList<string> allowed = Session.AllowedPages;
            int index = key - Key.D1;
            if (index < allowed.Count) Navigate(allowed[index], focusSearch: allowed[index] == "search");
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.C && CurrentPage == "search")
        {
            SearchPage.CopySelectedPath();
            e.Handled = true;
        }
        else if (key == Key.Escape && CurrentPage == "search" && SearchPage.ClosePreviewSheet())
        {
            e.Handled = true;
        }
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (Dialogs.IsOpen || FluentMenu.IsOpen || Typing) return;
        if (Session.Mode == ShellMode.Auth) return;
        if (Session.Mode == ShellMode.User)
        {
            if (e.Text == "/") { _find?.FocusSearch(); e.Handled = true; }
            else if (e.Text == "?") { ShortcutsDialog.Show(); e.Handled = true; }
            return;
        }
        if (e.Text == "/")
        {
            Navigate("search", focusSearch: true);
            e.Handled = true;
        }
        else if (e.Text == "?")
        {
            ShortcutsDialog.Show();
            e.Handled = true;
        }
    }

    private void OnHotkey()
    {
        Restore();
        if (Session.Mode == ShellMode.User) _find?.FocusSearch();
        else if (Session.Mode == ShellMode.Staff && Session.CanView("search")) Navigate("search", focusSearch: true);
    }

    // ==================================================================
    // Window: caption buttons, maximize, responsive bands, close to tray
    // ==================================================================

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Max_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnStateChanged()
    {
        bool max = WindowState == WindowState.Maximized;
        Root.Margin = max ? MicaHelper.MaximizedInset(this) : new Thickness(0);
        MaxIcon.Kind = max ? "i-win-restore" : "i-win-max";
        System.Windows.Automation.AutomationProperties.SetName(MaxButton, max ? "Restore" : "Maximize");
        if (WindowState != WindowState.Minimized)
            App.Service.UpdateSettings(s => s.WindowMaximized = max);
    }

    private void OnSize()
    {
        double w = ActualWidth;
        LayoutBand band = w >= 1180 ? LayoutBand.Wide : w >= 920 ? LayoutBand.Medium : w >= 720 ? LayoutBand.Narrow : LayoutBand.Tiny;
        DialogSurface.MaxHeight = Math.Max(200, ActualHeight - 32);
        if (band == Band && NavHost.Width > 0 && IsLoaded) return;
        Band = band;
        bool tiny = band == LayoutBand.Tiny;
        Crumb.Visibility = tiny || Session.Mode == ShellMode.User ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Visibility = tiny ? Visibility.Collapsed : Visibility.Visible;
        foreach (Button b in CaptionButtons.Children.OfType<Button>()) b.Width = tiny ? 40 : 46;
        ApplyNavWidth(animate: false);
        foreach (FrameworkElement page in _pages.Values) ((IPage)page).OnBand(band);
        _auth?.OnBand(band);
        _find?.OnBand(band);
        UpdateAccountButton();
        BandChanged?.Invoke(band);
    }

    /// <summary>Brings the window back from the tray or the taskbar.</summary>
    public void Restore()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = App.Service.Settings.WindowMaximized ? WindowState.Maximized : WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        IndexService s = App.Service;
        if (WindowState == WindowState.Normal)
            s.UpdateSettings(x => { x.WindowWidth = ActualWidth; x.WindowHeight = ActualHeight; });
        if (_quitting) return;
        if (s.Settings.KeepRunningWhenClosed)
        {
            // Hide to the tray: watching and indexing carry on.
            e.Cancel = true;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _tray?.ShowBalloon("DriveSync is still running", "It keeps your index up to date from the system tray.");
            }
            return;
        }
        e.Cancel = true;
        App.Quit();
    }

    /// <summary>Called by App.Quit: really close.</summary>
    public void Shutdown()
    {
        _quitting = true;
        _tick.Stop();
        _hotkey.Dispose();
        _tray?.Dispose();
        Close();
    }

    // ==================================================================
    // Actions shared by several places (tray, Home, Activity)
    // ==================================================================

    public void ToggleWatching()
    {
        IndexService s = App.Service;
        s.SetWatching(!s.Watching);
        Toasts.Show(s.Watching
            ? new Notice(NoticeKind.Ok, "Watching resumed", "DriveSync is tracking changes again.", Milliseconds: 3200)
            : new Notice(NoticeKind.Warn, "Watching paused", "Search still works, but new and changed files won't show up until you resume.", Milliseconds: 3200));
        CurrentPageObject?.OnDataChanged();
    }

    public async void RefreshNow()
    {
        IndexService s = App.Service;
        Task<JobOutcome>? job = s.TryRefresh();
        if (job == null) return;
        try
        {
            JobOutcome r = await job;
            int folders = s.Folders.Count(f => f.Status == RootStatus.Watching);
            Toasts.Show(new Notice(NoticeKind.Ok, "Index is up to date", $"{Fmt.Num(r.Files)} files checked in {folders} folder{(folders == 1 ? "" : "s")}."));
        }
        catch (Exception) { /* reported by the service */ }
    }
}

/// <summary>What the window tells each page.</summary>
public interface IPage
{
    void OnShown();
    void OnDataChanged();
    void OnTick();
    void OnBand(LayoutBand band);
}

/// <summary>Pages that show watcher events as they arrive.</summary>
public interface IActivityListener
{
    void OnActivity(ActivityEvent ev);
}
