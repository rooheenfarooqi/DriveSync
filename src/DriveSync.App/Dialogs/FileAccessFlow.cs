using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveSync.App.Controls;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Dialogs;

/// <summary>
/// The one-time file-access permission flow (design pages 10–14). Shown right after an account is
/// created, and on the first sign-in of an account an admin made. Nothing is read or indexed until
/// the person ticks folders here and Windows itself confirms them.
///
/// Clicking outside doesn't close it on the first run; Esc means "Not Now".
/// </summary>
public sealed class FileAccessFlow
{
    private enum Step { Ask, Pick, Granted, Denied }

    private readonly UserRecord _user;
    private readonly bool _firstRun;
    private readonly HashSet<string> _picks = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _extra = new();
    private readonly List<string> _approved = new();
    private Step _step = Step.Ask;
    private DialogHandle? _handle;
    private Border _surface = null!;
    private string? _refusalReason;

    private FileAccessFlow(UserRecord user, bool firstRun)
    {
        _user = user;
        _firstRun = firstRun;
    }

    /// <summary>Starts the flow at "Allow Access to Your Files".</summary>
    public static void Start(UserRecord user, bool firstRun = false) => new FileAccessFlow(user, firstRun).Run(Step.Ask);

    /// <summary>"Share another folder" from the File access dialog: starts at Choose folders.</summary>
    public static void StartAtFolders(UserRecord user) => new FileAccessFlow(user, firstRun: false).Run(Step.Pick);

    /// <summary>The flow that is on screen, so the screenshot tour can step it without a Windows prompt.</summary>
    private static FileAccessFlow? _showing;

    /// <summary>Screenshot tour only: jumps to the step Windows would have taken us to.</summary>
    internal static void ShowStepForTour(string step)
    {
        if (_showing == null) return;
        if (step == "granted")
        {
            _showing._approved.Clear();
            _showing._approved.AddRange(_showing._picks.Count > 0
                ? _showing._picks
                : CommonFolders().Take(2).Select(f => f.Path).Where(p => p.Length > 0));
            _showing._step = Step.Granted;
        }
        else
        {
            _showing._step = Step.Denied;
        }
        _showing.Draw();
    }

    private void Run(Step first)
    {
        _step = first;
        _showing = this;
        _surface = new Border();
        _handle = Ui.Dialog(_surface, label: "Allow Access to Your Files");
        // A first-run permission dialog can't be dismissed by clicking outside; Esc counts as "Not Now".
        _handle.Dismissable = false;
        _surface.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_step == Step.Denied) Finish(_approved.Count > 0 ? FileAccessState.Granted : FileAccessState.Denied);
            else NotNow();
        };
        Draw();
    }

    // ==================================================================

    private void Draw()
    {
        FrameworkElement content = _step switch
        {
            Step.Pick => DrawPick(),
            Step.Granted => DrawGranted(),
            Step.Denied => DrawDenied(),
            _ => DrawAsk(),
        };
        _surface.Child = content;
        Motion.Enter(content);
        _surface.Dispatcher.BeginInvoke(() => FocusDefault(content), System.Windows.Threading.DispatcherPriority.Input);
    }

    private static void FocusDefault(DependencyObject root)
    {
        if (root is FrameworkElement { Tag: "autofocus" } fe && fe.Focusable) { fe.Focus(); return; }
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            FocusDefault(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
    }

    // ---- Step 1: Allow Access to Your Files ----

    private FrameworkElement DrawAsk()
    {
        var frame = new DialogFrame(null, null);
        frame.Handle = _handle;

        var head = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var hero = new Border { Child = new Icon { Kind = "i-folder-open", Size = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        hero.SetResourceReference(FrameworkElement.StyleProperty, "PermissionHero");
        ((Icon)hero.Child).SetResourceReference(Icon.ForegroundProperty, "AccentBrush");
        head.Children.Add(hero);
        var dots = new StepDots { Step = 0, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(dots, 1);
        head.Children.Add(dots);
        frame.Body.Children.Add(head);

        frame.Body.Children.Add(Title("Allow Access to Your Files"));
        frame.Body.Children.Add(Description(
            "To provide relevant search results, the application needs permission to access selected files and folders " +
            "on your device. With your permission, the system will scan, index, and organize accessible file information " +
            "so you can easily search for your documents."));

        frame.Body.Children.Add(ExplanationRows());

        frame.AddButton("Not Now", click: NotNow);
        frame.AddButton("Allow Access", ButtonVariant.Primary, click: () => { _step = Step.Pick; Draw(); }, autofocus: true);
        return frame.Root;
    }

    private static Border ExplanationRows()
    {
        var list = new StackPanel();
        (string Icon, string Bold, string Tail, bool Muted)[] rows =
        {
            ("i-check", "Only the folders you choose.", " You pick them on the next step, and Windows asks you to confirm.", false),
            ("i-check", "Names, folders, sizes and dates", " are read so files show up in search.", false),
            ("i-check", "Text inside a file", " is read only when you open its summary.", false),
            ("i-shield", "", "Nothing is uploaded. You can change or remove access any time from File access in your profile menu.", true),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            var (icon, bold, tail, muted) = rows[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, i == rows.Length - 1 ? 0 : 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var glyph = new Icon { Kind = icon, Size = 16, Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            glyph.SetResourceReference(Icon.ForegroundProperty, muted ? "Text3Brush" : "AccentBrush");
            row.Children.Add(glyph);
            TextBlock text = Build.Rich((bold, true), (tail, false));
            if (muted)
            {
                // The last row names "File access" in bold, as in the prototype.
                text.Inlines.Clear();
                text.Inlines.Add(new System.Windows.Documents.Run("Nothing is uploaded. You can change or remove access any time from "));
                text.Inlines.Add(new System.Windows.Documents.Run("File access") { FontWeight = FontWeights.SemiBold });
                text.Inlines.Add(new System.Windows.Documents.Run(" in your profile menu."));
            }
            text.FontSize = 13;
            text.LineHeight = 19;
            text.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            list.Children.Add(row);
        }
        var box = new Border { Child = list };
        box.SetResourceReference(FrameworkElement.StyleProperty, "PermissionList");
        return box;
    }

    // ---- Step 2: Choose what DriveSync can read ----

    /// <summary>Documents, Desktop, Downloads and Pictures, at their real Windows paths.</summary>
    private static (string Name, string Path, string Sub)[] CommonFolders() => new[]
    {
        ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Reports, notes and office files"),
        ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Things you keep close at hand"),
        ("Downloads", DownloadsFolder(), "Files you saved from the web"),
        ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Photos and screenshots"),
    };

    /// <summary>Downloads has no SpecialFolder, so it is read from the known-folder registry entry.</summary>
    private static string DownloadsFolder()
    {
        try
        {
            object? path = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
                "{374DE290-123F-4565-9164-39C4925E467B}", null);
            if (path is string raw && raw.Length > 0) return Environment.ExpandEnvironmentVariables(raw);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            // Fall through to the usual place.
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    private FrameworkElement DrawPick()
    {
        var frame = new DialogFrame(null, null);
        frame.Handle = _handle;
        var already = Session.Accounts.GrantsOf(_user.Id).Select(g => g.FolderPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock eyebrow = Build.Text("Step 2 of 3", style: "Eyebrow");
        head.Children.Add(eyebrow);
        var dots = new StepDots { Step = 1, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(dots, 1);
        head.Children.Add(dots);
        frame.Body.Children.Add(head);

        frame.Body.Children.Add(Title("Choose what DriveSync can read"));
        frame.Body.Children.Add(Description("Tick the folders you want in your search results. Subfolders are included."));

        var options = CommonFolders().ToList();
        foreach (string path in _extra)
            options.Add((Path.GetFileName(path.TrimEnd('\\')), path, "Added by you"));

        var list = new StackPanel();
        UiButton go = null!;
        var hint = new TextBlock { Margin = new Thickness(0, 6, 0, 0) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "Hint");

        void UpdateGo()
        {
            int n = _picks.Count;
            go.Content = n > 0 ? $"Continue with {n} folder{(n > 1 ? "s" : "")}" : "Continue";
        }

        foreach (var (name, path, sub) in options)
        {
            if (string.IsNullOrEmpty(path)) continue;
            bool shared = already.Contains(path);
            var body = new StackPanel();
            var line = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
            line.Inlines.Add(new System.Windows.Documents.Run(name) { FontWeight = FontWeights.Medium });
            var detail = new System.Windows.Documents.Run(" · " + (shared ? "Already shared" : sub)) { FontSize = 12 };
            detail.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text3Brush");
            line.Inlines.Add(detail);
            body.Children.Add(line);
            TextBlock full = Build.Mono(path, 11, trim: false);
            full.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(full);

            var check = new CheckBox { Content = body, IsChecked = shared || _picks.Contains(path), IsEnabled = !shared };
            check.SetResourceReference(FrameworkElement.StyleProperty, "CheckRow");
            System.Windows.Automation.AutomationProperties.SetName(check, $"{name}. {path}");
            string captured = path;
            check.Checked += (_, _) => { _picks.Add(captured); hint.Text = ""; UpdateGo(); };
            check.Unchecked += (_, _) => { _picks.Remove(captured); hint.Text = ""; UpdateGo(); };
            list.Children.Add(check);
        }
        frame.Body.Children.Add(list);

        // "Another folder" plus Add, with the prototype's path validation.
        var addRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        addRow.ColumnDefinitions.Add(new ColumnDefinition());
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var input = new TextBox { FontSize = 12 };
        input.SetResourceReference(FrameworkElement.StyleProperty, "InputMono");
        Field.SetPlaceholder(input, @"Another folder, like D:\Work");
        System.Windows.Automation.AutomationProperties.SetName(input, "Another folder path");
        addRow.Children.Add(input);
        UiButton add = Build.Button("Add", "i-plus");
        add.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(add, 1);
        addRow.Children.Add(add);
        frame.Body.Children.Add(addRow);
        frame.Body.Children.Add(hint);

        void AddFolder()
        {
            IEnumerable<string> listed = options.Select(o => o.Item2);
            AccountRules.FolderPathResult result = AccountRules.SharedFolderPath(input.Text, listed);
            if (result.Error != null)
            {
                hint.Tag = "err";
                hint.Text = result.Error;
                Field.SetIsInvalid(input, true);
                return;
            }
            Field.SetIsInvalid(input, false);
            _extra.Add(result.Path!);
            _picks.Add(result.Path!);
            Draw();
        }

        add.Click += (_, _) => AddFolder();
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddFolder(); } };

        var note = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var windows = new Icon { Kind = "i-windows", Size = 14, Filled = true, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        windows.SetResourceReference(Icon.ForegroundProperty, "Text3Brush");
        note.Children.Add(windows);
        TextBlock noteText = Build.Text("Next, Windows asks you to confirm. DriveSync only gets the folders you approve there.",
            size: 11.5, brush: "Text3Brush");
        noteText.TextWrapping = TextWrapping.Wrap;
        note.Children.Add(noteText);
        frame.Body.Children.Add(note);

        frame.AddButton("Back", click: () => { _step = Step.Ask; Draw(); });
        go = frame.AddButton("Continue", ButtonVariant.Primary, click: () =>
        {
            if (_picks.Count == 0)
            {
                hint.Tag = "err";
                hint.Text = AccountRules.PickAtLeastOneFolder;
                return;
            }
            RunWindowsConsent();
        }, autofocus: true);
        UpdateGo();
        return frame.Root;
    }

    // ---- Step 3: the real Windows confirmation ----

    private void RunWindowsConsent()
    {
        ConsentResult result = FolderConsent.Confirm(App.Host, _picks.ToList());
        if (result.Outcome == ConsentOutcome.Granted)
        {
            _approved.Clear();
            _approved.AddRange(result.Approved);
            GrantFolders(_approved);
            _step = Step.Granted;
        }
        else
        {
            _refusalReason = result.Reason;
            _step = Step.Denied;
        }
        Draw();
    }

    /// <summary>Saves the grants and indexes the folders in the background, tagged with this account.</summary>
    private void GrantFolders(IReadOnlyList<string> paths)
    {
        Session.Accounts.AddGrants(_user, paths);
        Session.Accounts.CompleteFileAccess(_user, FileAccessState.Granted);
        App.Service.AddSharedFolders(_user.Id, _user.FirstName, paths);
    }

    // ---- "You're all set" ----

    private FrameworkElement DrawGranted()
    {
        var frame = new DialogFrame(null, null);
        frame.Handle = _handle;

        var hero = new Border { Margin = new Thickness(0, 0, 0, 16), Child = new Icon { Kind = "i-check", Size = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        hero.SetResourceReference(FrameworkElement.StyleProperty, "PermissionHero");
        hero.SetResourceReference(Border.BackgroundProperty, "OkSoftBrush");
        hero.SetResourceReference(Border.BorderBrushProperty, "OkBrush");
        ((Icon)hero.Child).SetResourceReference(Icon.ForegroundProperty, "OkBrush");
        frame.Body.Children.Add(hero);

        int n = _approved.Count;
        frame.Body.Children.Add(Title("You're all set"));
        frame.Body.Children.Add(Description(
            $"DriveSync can read the {(n == 1 ? "folder" : n + " folders")} you approved. " +
            $"Files from {(n == 1 ? "it" : "them")} will start appearing in your results in a moment."));
        frame.Body.Children.Add(FolderList(_approved));

        frame.AddButton("Start searching", ButtonVariant.Primary, click: () => Finish(FileAccessState.Granted), autofocus: true);
        return frame.Root;
    }

    // ---- "Access wasn't granted" ----

    private FrameworkElement DrawDenied()
    {
        var frame = new DialogFrame(null, null);
        frame.Handle = _handle;

        var hero = new Border { Margin = new Thickness(0, 0, 0, 16), Child = new Icon { Kind = "i-lock", Size = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        hero.SetResourceReference(FrameworkElement.StyleProperty, "PermissionHero");
        hero.SetResourceReference(Border.BackgroundProperty, "WarnSoftBrush");
        hero.SetResourceReference(Border.BorderBrushProperty, "WarnBrush");
        ((Icon)hero.Child).SetResourceReference(Icon.ForegroundProperty, "WarnBrush");
        frame.Body.Children.Add(hero);

        frame.Body.Children.Add(Title("Access wasn't granted"));
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16), LineHeight = 20 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Text2Brush");
        text.Inlines.Add(new System.Windows.Documents.Run(
            "That's fine. You can still search files your organisation already shares with DriveSync. " +
            "To include your own folders later, open your profile menu and choose "));
        text.Inlines.Add(new System.Windows.Documents.Run("File access") { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new System.Windows.Documents.Run("."));
        frame.Body.Children.Add(text);

        // When Windows itself refused (rather than the person cancelling), say what to check.
        if (_refusalReason != null)
            frame.Body.Children.Add(Build.Infobar("warn", "i-warn", Build.Text(_refusalReason, brush: "WarnTextBrush")));

        frame.AddButton("Try again", click: () => { _step = Step.Pick; Draw(); });
        frame.AddButton("Continue without access", ButtonVariant.Primary,
            click: () => Finish(_approved.Count > 0 ? FileAccessState.Granted : FileAccessState.Denied), autofocus: true);
        return frame.Root;
    }

    // ==================================================================

    private void NotNow()
    {
        bool hasFolders = Session.Accounts.GrantsOf(_user.Id).Count > 0;
        Finish(hasFolders ? _user.FileAccess : FileAccessState.Skipped);
        if (!hasFolders)
            Ui.Toast(NoticeKind.Info, "No files shared for now",
                "You can allow access any time from File access in your profile menu.", ms: 5000);
    }

    private void Finish(FileAccessState state)
    {
        _showing = null;
        Session.Accounts.CompleteFileAccess(_user, state);
        _handle?.Close();
        if (_firstRun) App.Host.EnterApp();
        else App.Host.RefreshUserSearchPage();
    }

    private static TextBlock Title(string text)
    {
        TextBlock t = Build.Text(text, style: "DialogTitle");
        t.FontSize = 22;
        return t;
    }

    private static TextBlock Description(string text)
    {
        TextBlock t = Build.Text(text, style: "Muted", margin: new Thickness(0, 0, 0, 16));
        t.TextWrapping = TextWrapping.Wrap;
        t.LineHeight = 20;
        return t;
    }

    /// <summary>The list of approved folders — never a file count, which Users must not see.</summary>
    internal static Border FolderList(IReadOnlyList<string> paths)
    {
        var list = new StackPanel();
        for (int i = 0; i < paths.Count; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, i == paths.Count - 1 ? 0 : 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var glyph = new Icon { Kind = "i-folder", Size = 16, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            glyph.SetResourceReference(Icon.ForegroundProperty, "AccentBrush");
            row.Children.Add(glyph);
            TextBlock path = Build.Mono(paths[i], 12, "Text2Brush", trim: false);
            path.TextWrapping = TextWrapping.Wrap;
            path.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(path, 1);
            row.Children.Add(path);
            list.Children.Add(row);
        }
        var box = new Border { Child = list };
        box.SetResourceReference(FrameworkElement.StyleProperty, "PermissionList");
        return box;
    }
}
