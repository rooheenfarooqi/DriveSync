using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DriveSync.App.Controls;
using DriveSync.App.Dialogs;
using DriveSync.App.Shell;
using DriveSync.Core;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;
using DriveSync.Core.Parsing;

namespace DriveSync.App.Pages;

/// <summary>
/// The user search page (design pages 15–23) — the only page a User ever sees. A big centred search
/// box over a large logo, quick filter chips and the person's own recent searches; once there is a
/// query the box moves into a top bar beside a small logo and the results appear below it.
///
/// It never shows a file or folder count, indexing status, storage, drive information, lookup timings
/// or anything from the management screens.
/// </summary>
public sealed class FindPage : UserControl
{
    // ---- query state ----
    private string _query = "";
    private TypeGroup _type = TypeGroup.All;
    private int _folderId = -1;
    private string _dateFilter = "any";
    private SortMode _sort = SortMode.Best;
    private int _shown = 10;
    private readonly HashSet<int> _openSummaries = new();

    private List<FileView> _results = new();
    private bool _fuzzy;

    // ---- layout ----
    private readonly Grid _root = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly StackPanel _page = new();
    private readonly ContentControl _bannerHost = new() { Focusable = false };
    private readonly Border _topBar = new();
    private readonly Grid _topBarGrid = new();
    private readonly StackPanel _hero = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Grid _heroSlot = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Grid _topSlot = new();
    private readonly StackPanel _body = new();
    private readonly WrapPanel _filters = new();
    private readonly StackPanel _resultsHost = new();
    private readonly Border _findBox;
    private readonly TextBox _input = new();
    private readonly UiButton _clear;
    private readonly Button _brand;
    private readonly TextBlock _brandTitle;

    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly DispatcherTimer _rememberTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly Dictionary<string, string> _snippets = new();
    private LayoutBand _band = LayoutBand.Wide;
    private bool _settingText;

    public FindPage()
    {
        // ---- the search box, moved between the hero and the top bar ----
        _input.SetResourceReference(FrameworkElement.StyleProperty, "FindInput");
        System.Windows.Automation.AutomationProperties.SetName(_input, "Search files");
        _input.VerticalAlignment = VerticalAlignment.Center;
        _clear = new UiButton { Variant = ButtonVariant.Ghost, Small = true, IconOnly = true, Icon = "i-x", Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(_clear, "Clear search");
        _clear.Click += (_, _) => SetQuery("");

        var boxGrid = new Grid { Margin = new Thickness(20, 0, 8, 0) };
        boxGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        boxGrid.ColumnDefinitions.Add(new ColumnDefinition());
        boxGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glass = new Icon { Kind = "i-search", Size = 20, VerticalAlignment = VerticalAlignment.Center };
        glass.SetResourceReference(Icon.ForegroundProperty, "Text2Brush");
        boxGrid.Children.Add(glass);
        _input.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(_input, 1);
        boxGrid.Children.Add(_input);
        Grid.SetColumn(_clear, 2);
        boxGrid.Children.Add(_clear);

        _findBox = new Border { Height = 54, BorderThickness = new Thickness(1), Child = boxGrid };
        // Keeps its ends semicircular as it switches between 54 px on the home screen and 44 px in the bar.
        PillShape.SetIsPill(_findBox, true);
        _findBox.SetResourceReference(Border.BackgroundProperty, "SearchBoxBrush");
        _findBox.SetResourceReference(Border.BorderBrushProperty, "Stroke2Brush");
        _findBox.SetResourceReference(UIElement.EffectProperty, "Shadow2");
        _input.TextChanged += OnTextChanged;
        _input.PreviewKeyDown += OnInputKey;
        _input.GotKeyboardFocus += (_, _) => FocusRing(true);
        _input.LostKeyboardFocus += (_, _) => FocusRing(false);

        // ---- the top bar: small logo, then the box ----
        _brandTitle = Build.Text("DriveSync", size: 18, weight: FontWeights.SemiBold);
        _brandTitle.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        var brandRow = new StackPanel { Orientation = Orientation.Horizontal };
        brandRow.Children.Add(Logo(28));
        _brandTitle.Margin = new Thickness(10, 0, 0, 0);
        brandRow.Children.Add(_brandTitle);
        _brand = new Button { Content = brandRow };
        _brand.SetResourceReference(FrameworkElement.StyleProperty, "BrandButton");
        System.Windows.Automation.AutomationProperties.SetName(_brand, "Search home");
        _brand.Click += (_, _) => GoHome();

        _topBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _topBarGrid.ColumnDefinitions.Add(new ColumnDefinition());
        _topBarGrid.Margin = new Thickness(28, 10, 28, 10);
        _topBarGrid.Children.Add(_brand);
        _topSlot.Margin = new Thickness(20, 0, 0, 0);
        _topSlot.HorizontalAlignment = HorizontalAlignment.Stretch;
        _topSlot.MaxWidth = 660;
        Grid.SetColumn(_topSlot, 1);
        _topBarGrid.Children.Add(_topSlot);
        _topBar.Child = _topBarGrid;
        _topBar.MinHeight = 64;
        _topBar.BorderThickness = new Thickness(0, 0, 0, 1);
        _topBar.BorderBrush = Brushes.Transparent;

        // ---- the hero ----
        _hero.Margin = new Thickness(24, 0, 24, 32);
        _body.Margin = new Thickness(28, 4, 28, 32);
        _filters.Margin = new Thickness(0, 12, 0, 6);
        _body.Children.Add(_filters);
        _resultsHost.MaxWidth = 760;
        _resultsHost.HorizontalAlignment = HorizontalAlignment.Left;
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_resultsHost, System.Windows.Automation.AutomationLiveSetting.Polite);
        _body.Children.Add(_resultsHost);

        _page.Children.Add(_hero);
        _page.Children.Add(_body);
        _page.Children.Add(Footer());
        _scroll.Content = _page;

        // The banner and the search bar stay put; only the hero, filters and results scroll under them.
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.Children.Add(_bannerHost);
        Grid.SetRow(_topBar, 1);
        _root.Children.Add(_topBar);
        Grid.SetRow(_scroll, 2);
        _root.Children.Add(_scroll);

        var surface = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = _root };
        surface.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        surface.SetResourceReference(Border.BackgroundProperty, "ContentBrush");
        Content = surface;

        _heroSlot.SizeChanged += (_, _) => SizeSearchBox();
        _topSlot.SizeChanged += (_, _) => SizeSearchBox();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Run(); };
        _rememberTimer.Tick += (_, _) =>
        {
            _rememberTimer.Stop();
            if (_results.Count > 0) Remember(_query);
        };
    }

    // ==================================================================
    // Showing and refreshing
    // ==================================================================

    /// <summary>Rebuilds the whole page from the current account and the saved search-page settings.</summary>
    public void Refresh()
    {
        SearchPageConfig page = Session.Page;
        _brandTitle.Text = page.Title;
        _input.SetValue(Field.PlaceholderProperty, page.Placeholder);
        BuildHero(page);
        BuildBanner();
        ApplyQueryLayout();
        if (_query.Length > 0) Run();
        else { _filters.Children.Clear(); _resultsHost.Children.Clear(); }
    }

    /// <summary>The search box takes focus when the page opens, as the design asks.</summary>
    public void FocusSearch()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (App.Host.Dialogs.IsOpen) return;
            _input.Focus();
            _input.CaretIndex = _input.Text.Length;
        }, DispatcherPriority.Input);
    }

    /// <summary>Back to the home state: the big logo, the chips and an empty box.</summary>
    public void GoHome()
    {
        _openSummaries.Clear();
        SetQuery("");
        FocusSearch();
    }

    /// <summary>Clears the query and the filters when a different person signs in.</summary>
    public void Reset()
    {
        _query = "";
        _type = TypeGroup.All;
        _folderId = -1;
        _dateFilter = "any";
        _sort = SortMode.Best;
        _shown = 10;
        _openSummaries.Clear();
        _results = new List<FileView>();
        _snippets.Clear();
        _settingText = true;
        _input.Text = "";
        _settingText = false;
        _clear.Visibility = Visibility.Collapsed;
    }

    /// <summary>Screenshot tour only: types a query without waiting for the debounce.</summary>
    internal void SetQueryForTour(string query) => SetQuery(query);

    /// <summary>Screenshot tour only: opens the first result's inline Summary panel.</summary>
    internal void OpenFirstSummaryForTour()
    {
        if (_results.Count == 0) return;
        _openSummaries.Clear();
        _openSummaries.Add(_results[0].Id);
        DrawResults();
    }

    public void OnBand(LayoutBand band)
    {
        _band = band;
        bool tiny = band == LayoutBand.Tiny;
        bool narrow = band is LayoutBand.Narrow or LayoutBand.Tiny;
        _topBarGrid.Margin = narrow ? new Thickness(16, 10, 16, 10) : new Thickness(28, 10, 28, 10);
        _brandTitle.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        _hero.Margin = new Thickness(tiny ? 16 : 24, 0, tiny ? 16 : 24, 32);
        BuildHero(Session.Page);
        ApplyQueryLayout();
    }

    // ==================================================================
    // The home state
    // ==================================================================

    private void BuildHero(SearchPageConfig page)
    {
        _hero.Children.Clear();
        bool narrow = _band is LayoutBand.Narrow or LayoutBand.Tiny;

        var mark = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        mark.Children.Add(Logo(narrow ? 42 : 58));
        TextBlock title = Build.Text(page.Title, size: narrow ? 38 : 54, weight: FontWeights.Bold);
        title.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        title.Margin = new Thickness(14, 0, 0, 0);
        mark.Children.Add(title);
        _hero.Children.Add(mark);

        TextBlock tagline = Build.Text(page.Tagline, size: 15, brush: "Text2Brush");
        tagline.HorizontalAlignment = HorizontalAlignment.Center;
        tagline.Margin = new Thickness(0, 10, 0, 18);
        _hero.Children.Add(tagline);

        _heroSlot.Margin = new Thickness(0, 0, 0, 18);
        _hero.Children.Add(_heroSlot);

        if (page.ShowQuickFilters) _hero.Children.Add(QuickFilters());

        IReadOnlyList<string> recent = Session.Me is { } me ? Session.Accounts.RecentSearches(me.Id) : Array.Empty<string>();
        if (page.ShowRecentSearches && recent.Count > 0)
        {
            var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
            foreach (string q in recent.Take(5))
            {
                string pick = q;
                chips.Children.Add(Build.Chip(q, "i-history", () => { SetQuery(pick); Remember(pick); }));
            }
            _hero.Children.Add(chips);
        }

        if (BuildHint() is { } hint) _hero.Children.Add(hint);
        // The hero sits about 9% of the window down, like the design.
        _hero.Margin = new Thickness(_hero.Margin.Left, Math.Max(48, ActualHeight * 0.09), _hero.Margin.Right, 32);
    }

    private WrapPanel QuickFilters()
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(row, "Quick filters");
        (TypeGroup Group, string Label, string Icon)[] chips =
        {
            (TypeGroup.Doc, "Documents", "i-doc"),
            (TypeGroup.Pdf, "PDFs", "i-doc"),
            (TypeGroup.Slides, "Presentations", "i-slides"),
            (TypeGroup.Sheet, "Spreadsheets", "i-sheet"),
            (TypeGroup.Image, "Images", "i-image"),
        };
        foreach (var (group, label, icon) in chips)
        {
            TypeGroup pick = group;
            Button chip = Build.Chip(label, icon, () =>
            {
                // Clicking the chip toggles that type filter.
                _type = _type == pick ? TypeGroup.All : pick;
                _shown = 10;
                BuildHero(Session.Page);
                FocusSearch();
                if (_query.Length > 0) Run();
            });
            if (_type == pick)
            {
                chip.SetResourceReference(Control.BackgroundProperty, "AccentSoftBrush");
                chip.SetResourceReference(Control.BorderBrushProperty, "AccentLineBrush");
                chip.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            }
            System.Windows.Automation.AutomationProperties.SetName(chip, label);
            row.Children.Add(chip);
        }
        return row;
    }

    /// <summary>The pill that appears when this person hasn't shared any folders (design page 22).</summary>
    private Border? BuildHint()
    {
        UserRecord? me = Session.Me;
        if (me == null || Session.Accounts.PreviewingUserPage || me.FileAccess == FileAccessState.Granted) return null;

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Icon { Kind = "i-folder-open", Size = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(Icon.ForegroundProperty, "Text2Brush");
        row.Children.Add(icon);
        TextBlock text = Build.Text(
            me.FileAccess == FileAccessState.Denied
                ? "Windows didn't allow access to your folders."
                : "Your own folders aren't in your results yet.",
            size: 12.5, brush: "Text2Brush");
        text.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var link = new Button { Content = "Allow access", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        link.SetResourceReference(FrameworkElement.StyleProperty, "LinkButton");
        link.Click += (_, _) => FileAccessDialog.Show();
        Grid.SetColumn(link, 2);
        row.Children.Add(link);

        var pill = new Border { Child = row, MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        pill.SetResourceReference(FrameworkElement.StyleProperty, "FindHint");
        return pill;
    }

    /// <summary>"You're previewing the search page exactly as users see it." (design page 31).</summary>
    private void BuildBanner()
    {
        if (!Session.Accounts.PreviewingUserPage)
        {
            _bannerHost.Content = null;
            return;
        }
        var row = new Grid { Margin = new Thickness(28, 8, 28, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new Icon { Kind = "i-eye", Size = 16, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        TextBlock text = Build.Text("You're previewing the search page exactly as users see it.", size: 12.5);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        UiButton back = Build.Button("Back to admin", small: true, onClick: () => App.Host.StopPreviewingUserPage());
        Grid.SetColumn(back, 2);
        row.Children.Add(back);

        var banner = new Border { Child = row, BorderThickness = new Thickness(0, 0, 0, 1) };
        banner.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        banner.SetResourceReference(Border.BorderBrushProperty, "AccentLineBrush");
        _bannerHost.Content = banner;
    }

    private static Image Logo(double size)
    {
        var image = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Logo.png")),
            Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private static Border Footer()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var shield = new Icon { Kind = "i-shield", Size = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        shield.SetResourceReference(Icon.ForegroundProperty, "Text3Brush");
        row.Children.Add(shield);
        row.Children.Add(Build.Text("Your files stay on this device.", size: 12, brush: "Text3Brush"));
        return new Border { Child = row, Padding = new Thickness(24, 20, 24, 28) };
    }

    // ==================================================================
    // Query state
    // ==================================================================

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingText) return;
        _clear.Visibility = _input.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool had = _query.Length > 0;
        _query = _input.Text;
        _shown = 10;
        _openSummaries.Clear();
        if (had != (_query.Length > 0))
        {
            ApplyQueryLayout();
            if (_query.Length == 0) { _filters.Children.Clear(); _resultsHost.Children.Clear(); return; }
        }
        // Search as you type, with the design's ~60 ms debounce.
        _debounce.Stop();
        _debounce.Start();
    }

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _debounce.Stop();
            Run();
            Remember(_query);
        }
        else if (e.Key == Key.Escape && _query.Length > 0)
        {
            e.Handled = true;
            SetQuery("");
        }
    }

    private void SetQuery(string text)
    {
        _settingText = true;
        _input.Text = text;
        _settingText = false;
        _clear.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool had = _query.Length > 0;
        _query = text;
        _shown = 10;
        _openSummaries.Clear();
        if (had != (text.Length > 0)) ApplyQueryLayout();
        if (text.Length > 0) Run();
        else { _filters.Children.Clear(); _resultsHost.Children.Clear(); BuildHero(Session.Page); }
    }

    /// <summary>Moves the search box between the hero and the top bar, and shows or hides the results.</summary>
    private void ApplyQueryLayout()
    {
        bool hasQuery = _query.Length > 0;
        // The body is indented so filters and results line up with the search box, not the logo.
        double gutter = _band is LayoutBand.Narrow or LayoutBand.Tiny ? 16 : 28;
        double indent = _band is LayoutBand.Narrow or LayoutBand.Tiny ? gutter : gutter + _brand.ActualWidth + 20;
        _body.Margin = new Thickness(indent, 4, gutter, _band == LayoutBand.Tiny ? 24 : 32);
        Grid slot = hasQuery ? _topSlot : _heroSlot;
        if (_findBox.Parent is Grid old && old != slot) old.Children.Remove(_findBox);
        if (!slot.Children.Contains(_findBox)) slot.Children.Add(_findBox);

        _findBox.Height = hasQuery ? 44 : 54;
        _findBox.MaxWidth = hasQuery ? 660 : 680;
        // Against the logo in the top bar; centred under the title on the home screen.
        _findBox.HorizontalAlignment = hasQuery ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        SizeSearchBox();
        _findBox.Effect = hasQuery ? null : (Effect)Application.Current.Resources["Shadow2"];
        _hero.Visibility = hasQuery ? Visibility.Collapsed : Visibility.Visible;
        _body.Visibility = hasQuery ? Visibility.Visible : Visibility.Collapsed;
        _brand.Visibility = hasQuery ? Visibility.Visible : Visibility.Hidden;
        _topBar.Background = hasQuery ? ThemeManager.Res("StickyHeadBrush") : Brushes.Transparent;
        _topBar.BorderBrush = hasQuery ? ThemeManager.Res("StrokeBrush") : Brushes.Transparent;
        if (!hasQuery) _scroll.ScrollToTop();
    }

    /// <summary>The design's widths: 660 px beside the logo, 680 px on the home screen, or less if the window is narrow.</summary>
    private void SizeSearchBox()
    {
        bool hasQuery = _query.Length > 0;
        double room = hasQuery ? _topSlot.ActualWidth : _heroSlot.ActualWidth;
        if (room < 1) return;
        _findBox.Width = Math.Max(200, Math.Min(hasQuery ? 660 : 680, room));
    }

    private void FocusRing(bool on)
    {
        _findBox.SetResourceReference(Border.BorderBrushProperty, on ? "AccentLineBrush" : "Stroke2Brush");
    }

    private void Remember(string query)
    {
        if (Session.Accounts.PreviewingUserPage || Session.Me is not { } me) return;
        Session.Accounts.RememberSearch(me.Id, query);
    }

    // ==================================================================
    // Running the search
    // ==================================================================

    private void Run()
    {
        if (_query.Trim().Length == 0 && _type == TypeGroup.All && _folderId < 0 && _dateFilter == "any")
        {
            _results = new List<FileView>();
            DrawFilters();
            DrawResults();
            return;
        }

        var request = new SearchRequest
        {
            Query = _query,
            Type = _type,
            RootId = _folderId,
            ModifiedSince = SinceTicks(_dateFilter),
            Sort = _sort,
            Take = 200,
            OwnerUserId = Session.SearchOwnerId,
        };
        // recordLookup is off: lookup timings are an admin thing and must never reach a User's page.
        SearchResult result = App.Service.Search(request, recordLookup: Session.Mode != ShellMode.User);
        IndexEngine engine = App.Service.Engine;
        _results = result.Ids.Select(engine.GetFile).ToList();
        _fuzzy = result.Fuzzy;

        DrawFilters();
        DrawResults();

        // Remembered once the results have settled, as in the prototype.
        _rememberTimer.Stop();
        _rememberTimer.Start();
    }

    private static long SinceTicks(string filter) => filter switch
    {
        "today" => DateTime.Now.AddDays(-1).Ticks,
        "week" => DateTime.Now.AddDays(-7).Ticks,
        "month" => DateTime.Now.AddMonths(-1).Ticks,
        "year" => new DateTime(DateTime.Now.Year, 1, 1).Ticks,
        _ => 0,
    };

    // ==================================================================
    // Filters
    // ==================================================================

    private void DrawFilters()
    {
        _filters.Children.Clear();

        var type = new DropDown { Label = "Type", Margin = new Thickness(0, 0, 8, 6) };
        type.SetOptions(new[]
        {
            new DropOption(TypeGroup.All, "Any type"), new DropOption(TypeGroup.Doc, "Documents"), new DropOption(TypeGroup.Pdf, "PDFs"),
            new DropOption(TypeGroup.Sheet, "Spreadsheets"), new DropOption(TypeGroup.Slides, "Presentations"), new DropOption(TypeGroup.Text, "Text & notes"),
            new DropOption(TypeGroup.Image, "Images"), new DropOption(TypeGroup.Code, "Code"), new DropOption(TypeGroup.Other, "Other"),
        }, _type);
        type.Changed += v => { _type = (TypeGroup)v; _shown = 10; Run(); };
        _filters.Children.Add(type);

        var date = new DropDown { Label = "Date", Margin = new Thickness(0, 0, 8, 6) };
        date.SetOptions(new[]
        {
            new DropOption("any", "Any time"), new DropOption("today", "Last 24 hours"), new DropOption("week", "Past week"),
            new DropOption("month", "Past month"), new DropOption("year", "This year"),
        }, _dateFilter);
        date.Changed += v => { _dateFilter = (string)v; _shown = 10; Run(); };
        _filters.Children.Add(date);

        // Location: the organisation folders plus the ones this person shared, never anyone else's.
        var location = new DropDown { Label = "Location", Margin = new Thickness(0, 0, 8, 6) };
        var places = new List<DropOption> { new(-1, "Anywhere") };
        foreach (IndexedFolder folder in Session.VisibleFolders)
            places.Add(new DropOption(folder.Id, Session.FolderLabel(folder)));
        location.SetOptions(places, _folderId);
        location.Changed += v => { _folderId = (int)v; _shown = 10; Run(); };
        _filters.Children.Add(location);

        var sort = new DropDown { Label = "Sort", Margin = new Thickness(0, 0, 8, 6) };
        sort.SetOptions(new[]
        {
            new DropOption(SortMode.Best, "Most relevant"), new DropOption(SortMode.Modified, "Newest"), new DropOption(SortMode.Name, "Name"),
        }, _sort);
        sort.Changed += v => { _sort = (SortMode)v; Run(); };
        _filters.Children.Add(sort);

        if (HasFilters)
        {
            UiButton clear = Build.Button("Clear filters", "i-x", ButtonVariant.Ghost, small: true, onClick: ClearFilters);
            clear.Margin = new Thickness(0, 0, 8, 6);
            _filters.Children.Add(clear);
        }

        if (_results.Count > 0)
        {
            TextBlock count = Build.Text($"{Fmt.Num(_results.Count)} result{(_results.Count == 1 ? "" : "s")}",
                size: 12.5, brush: "Text3Brush", margin: new Thickness(4, 0, 0, 6));
            _filters.Children.Add(count);
        }
    }

    private bool HasFilters => _type != TypeGroup.All || _dateFilter != "any" || _folderId >= 0 || _sort != SortMode.Best;

    private void ClearFilters()
    {
        _type = TypeGroup.All;
        _dateFilter = "any";
        _folderId = -1;
        _sort = SortMode.Best;
        _shown = 10;
        Run();
    }

    // ==================================================================
    // Results
    // ==================================================================

    private void DrawResults()
    {
        _resultsHost.Children.Clear();
        SearchPageConfig page = Session.Page;

        // "Search isn't available right now" — the index is empty or still loading.
        if (App.Service.IsCleared || !App.Service.IsLoaded)
        {
            _resultsHost.Children.Add(new EmptyState
            {
                Icon = "i-search",
                Title = "Search isn't available right now",
                Message = "Please try again in a few minutes. If it keeps happening, contact your DriveSync admin.",
            });
            return;
        }

        if (_results.Count == 0)
        {
            var state = new StackPanel { Margin = new Thickness(0, 28, 0, 28), HorizontalAlignment = HorizontalAlignment.Left };
            TextBlock title = Build.Text($"No files match “{_query}”", size: 17, weight: FontWeights.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            state.Children.Add(title);
            TextBlock message = Build.Text("Try fewer or different words, check the spelling, or search part of a file name.",
                brush: "Text2Brush", margin: new Thickness(0, 8, 0, 0));
            message.TextWrapping = TextWrapping.Wrap;
            state.Children.Add(message);
            if (_type != TypeGroup.All || _dateFilter != "any" || _folderId >= 0)
            {
                UiButton without = Build.Button("Search without filters", "i-filter", onClick: ClearFilters);
                without.HorizontalAlignment = HorizontalAlignment.Left;
                without.Margin = new Thickness(0, 16, 0, 0);
                state.Children.Add(without);
            }
            _resultsHost.Children.Add(state);
            return;
        }

        if (_fuzzy)
        {
            Border notice = Build.Infobar("info", "i-info",
                Build.Text("No exact matches. Showing files with similar names.", brush: "TextBrush"));
            notice.Margin = new Thickness(0, 6, 0, 4);
            _resultsHost.Children.Add(notice);
        }

        var terms = ParsedQuery.Parse(_query).Terms;
        List<FileView> list = _results.Take(_shown).ToList();
        for (int i = 0; i < list.Count; i++)
            _resultsHost.Children.Add(ResultRow(list[i], terms, page, last: i == list.Count - 1));

        if (_results.Count > _shown)
        {
            UiButton more = Build.Button("More results", "i-chev", onClick: () => { _shown += 10; DrawResults(); });
            more.HorizontalAlignment = HorizontalAlignment.Left;
            more.Margin = new Thickness(0, 18, 0, 0);
            _resultsHost.Children.Add(more);
        }
    }

    private FrameworkElement ResultRow(FileView file, IReadOnlyList<string> terms, SearchPageConfig page, bool last)
    {
        bool compact = page.Compact;
        var card = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };

        // Source line: the round type glyph and the folder breadcrumb.
        var source = new StackPanel { Orientation = Orientation.Horizontal };
        FileGlyph glyph = Build.Glyph(file.Kind, file.Extension);
        glyph.Round = true;
        glyph.Margin = new Thickness(0, 0, 10, 0);
        source.Children.Add(glyph);
        source.Children.Add(Breadcrumb(file, page));
        card.Children.Add(source);

        // The file name, highlighted and clickable.
        var name = new TextBlock
        {
            FontSize = compact ? 16 : 18, FontWeight = FontWeights.Medium, LineHeight = compact ? 22 : 25,
            TextWrapping = TextWrapping.Wrap,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        Highlight.SetSpec(name, HighlightOf(file.Name, terms));
        var title = new Button { Content = name, Margin = new Thickness(0, 6, 0, 0) };
        title.SetResourceReference(FrameworkElement.StyleProperty, "ResultTitle");
        System.Windows.Automation.AutomationProperties.SetName(title, "Open " + file.Name);
        title.Click += (_, _) => Ui.Open(file);
        title.MouseEnter += (_, _) => name.TextDecorations = TextDecorations.Underline;
        title.MouseLeave += (_, _) => name.TextDecorations = null;
        card.Children.Add(title);

        // "<date> — <one-line summary>", or just the date and size when summaries are off.
        var snippet = new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, LineHeight = 21, MaxWidth = 700 };
        snippet.SetResourceReference(TextBlock.ForegroundProperty, "Text2Brush");
        if (compact)
        {
            snippet.TextTrimming = TextTrimming.CharacterEllipsis;
            snippet.TextWrapping = TextWrapping.NoWrap;
        }
        var stamp = new System.Windows.Documents.Run(page.ShowSummaries ? Fmt.Rel(file.Modified) + " — " : $"{Fmt.Rel(file.Modified)} · {Fmt.Size(file.Size)}");
        stamp.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text3Brush");
        snippet.Inlines.Add(stamp);
        if (page.ShowSummaries) snippet.Inlines.Add(new System.Windows.Documents.Run(Snippet(file)));
        card.Children.Add(snippet);

        // Summary / Open / Show in folder, plus the offline pill.
        bool offline = Ui.IsOffline(file);
        bool open = _openSummaries.Contains(file.Id);
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (page.ShowSummaries)
        {
            UiButton summary = Build.Button(open ? "Hide summary" : "Summary", "i-sparkle",
                open ? ButtonVariant.Default : ButtonVariant.Ghost, small: true,
                onClick: () =>
                {
                    if (!_openSummaries.Add(file.Id)) _openSummaries.Remove(file.Id);
                    DrawResults();
                });
            summary.Margin = new Thickness(0, 0, 6, 0);
            actions.Children.Add(summary);
        }
        UiButton openButton = Build.Button("Open", "i-open", ButtonVariant.Ghost, small: true, onClick: () => Ui.Open(file));
        openButton.Margin = new Thickness(0, 0, 6, 0);
        actions.Children.Add(openButton);
        UiButton reveal = Build.Button("Show in folder", "i-folder-open", ButtonVariant.Ghost, small: true, onClick: () => Ui.Reveal(file));
        reveal.Margin = new Thickness(0, 0, 6, 0);
        actions.Children.Add(reveal);
        if (offline)
        {
            Pill pill = Build.Pill("warn", "Not available right now");
            pill.VerticalAlignment = VerticalAlignment.Center;
            actions.Children.Add(pill);
        }
        card.Children.Add(actions);

        if (open) card.Children.Add(SummaryPanel(file));

        var row = new Border
        {
            Child = card,
            Padding = new Thickness(0, compact ? 11 : 18, 0, compact ? 11 : 18),
            BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1),
        };
        row.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        Motion.Enter(row);
        return row;
    }

    /// <summary>"Semester 7 › Cloud Computing" — the indexed folder, then the folders below it.</summary>
    private static TextBlock Breadcrumb(FileView file, SearchPageConfig page)
    {
        IndexedFolder? root = App.Service.FolderOf(file.RootId);
        string rootName = root != null ? Session.FolderLabel(root) : Path.GetPathRoot(file.Folder)?.TrimEnd('\\') ?? "";
        var text = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Text2Brush");
        var head = new System.Windows.Documents.Run(rootName) { FontWeight = FontWeights.Medium };
        head.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextBrush");
        text.Inlines.Add(head);
        if (page.ShowLocation && root != null && file.Folder.Length > root.Path.Length)
        {
            string relative = file.Folder[root.Path.Length..].Trim('\\');
            if (relative.Length > 0)
                text.Inlines.Add(new System.Windows.Documents.Run(" › " + relative.Replace("\\", " › ")));
        }
        return text;
    }

    /// <summary>
    /// The one-line summary under a result. Snippets are cached by file and modified time, so scrolling
    /// back to a result never re-reads it; a file that has not been read yet is parsed in the background
    /// and the row redrawn when it lands.
    /// </summary>
    private string Snippet(FileView file)
    {
        string key = file.Id + ":" + file.Modified.Ticks;
        if (_snippets.TryGetValue(key, out string? cached)) return cached;

        string text;
        if (file.Kind == FileKind.Image) text = $"Image · {Fmt.Size(file.Size)}";
        else if (file.Kind is FileKind.Zip or FileKind.Db)
            text = $"{FileKinds.Short(file.Kind)} · {Fmt.Size(file.Size)} · preview not available for this type";
        else
        {
            int sentences = App.Service.Settings.SummaryLength;
            PreviewResult? ready = PreviewService.Cached(file, sentences);
            if (ready?.State == PreviewState.Locked)
            {
                text = "This file is open in another app right now, so its preview isn’t available.";
            }
            else
            {
                string? first = ready?.Summary?.Sentences.FirstOrDefault();
                if (first == null)
                {
                    StartSnippetParse(file, key, sentences);
                    return "";
                }
                text = Shorten(first);
            }
        }
        _snippets[key] = text;
        return text;
    }

    /// <summary>Files being read right now, so the same one is never queued twice.</summary>
    private readonly HashSet<string> _parsing = new();

    private void StartSnippetParse(FileView file, string key, int sentences)
    {
        if (!_parsing.Add(key)) return;
        Task.Run(() => PreviewService.Analyze(file, sentences, CancellationToken.None)).ContinueWith(t =>
            Dispatcher.BeginInvoke(() =>
            {
                _parsing.Remove(key);
                string? first = t.IsFaulted ? null : t.Result.Summary?.Sentences.FirstOrDefault();
                _snippets[key] = first == null ? "" : Shorten(first);
                if (_query.Length > 0 && IsVisible) DrawResults();
            }, DispatcherPriority.Background), TaskScheduler.Default);
    }

    private static string Shorten(string sentence)
    {
        if (sentence.Length <= 220) return sentence;
        string cut = sentence[..217];
        int space = cut.LastIndexOf(' ');
        return (space > 40 ? cut[..space] : cut) + "…";
    }

    /// <summary>
    /// The inline Summary panel (design page 17): key sentences, keywords that search when clicked, and
    /// read time, size and changed date. Its messages never mention settings or limits.
    /// </summary>
    private FrameworkElement SummaryPanel(FileView file)
    {
        var body = new StackPanel();
        var panel = new Border
        {
            Child = body, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(18, 16, 18, 16),
            MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left,
        };
        panel.SetResourceReference(FrameworkElement.StyleProperty, "PermissionList");

        int sentences = App.Service.Settings.SummaryLength;
        PreviewResult? result = PreviewService.Blocker(file, Ui.IsOffline(file), App.Service.Settings.MaxParseMb, force: false)
                                ?? PreviewService.Cached(file, sentences);

        string? message = result?.State switch
        {
            PreviewState.Offline => "This file is on a drive that isn’t connected right now. Try again later.",
            PreviewState.Locked => "This file is open in another app, so its summary isn’t available. Close it there and try again.",
            PreviewState.Image => "Images don’t have text to summarize. Open it to view it.",
            PreviewState.Unsupported => "DriveSync can’t preview this type of file. Open it to see what’s inside.",
            PreviewState.TooLarge => "This file is too large to summarize here. Open it to read it.",
            PreviewState.Missing => "That file isn’t there any more. It may have been moved or deleted.",
            PreviewState.Error => "DriveSync couldn’t read this file. Open it to see what’s inside.",
            _ => null,
        };

        if (message != null)
        {
            body.Children.Add(Message(message));
            Motion.Enter(panel);
            return panel;
        }

        if (result?.Summary == null)
        {
            var loading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            loading.Children.Add(new Dot { State = "busy", VerticalAlignment = VerticalAlignment.Center });
            loading.Children.Add(Build.Text("Reading the file…", size: 12, brush: "Text3Brush", margin: new Thickness(8, 0, 0, 0)));
            body.Children.Add(loading);
            foreach (double fraction in new[] { 0.95, 0.85, 0.6 })
                body.Children.Add(new Skeleton { Width = 620 * fraction, HorizontalAlignment = HorizontalAlignment.Left });
            StartSummaryParse(file, sentences);
            Motion.Enter(panel);
            return panel;
        }

        Summary summary = result.Summary;
        body.Children.Add(Build.Text(summary.IsCode ? "Overview" : "Summary", style: "Eyebrow"));
        foreach (string sentence in summary.Sentences)
        {
            TextBlock line = Build.Text(sentence, margin: new Thickness(0, 8, 0, 0));
            line.TextWrapping = TextWrapping.Wrap;
            line.LineHeight = 21;
            line.MaxWidth = 660;
            line.VerticalAlignment = VerticalAlignment.Top;
            body.Children.Add(line);
        }

        if (summary.Keywords.Count > 0)
        {
            var keywords = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            foreach (string keyword in summary.Keywords.Take(6))
            {
                string pick = keyword;
                keywords.Children.Add(Build.Chip(keyword, null, () => { SetQuery(pick); Remember(pick); }));
            }
            body.Children.Add(keywords);
        }

        int minutes = Math.Max(1, (int)Math.Round(summary.Words / 220.0));
        body.Children.Add(Build.Text($"About {minutes} min read · {Fmt.Size(file.Size)} · changed {Fmt.Rel(file.Modified)}",
            size: 12, brush: "Text3Brush", margin: new Thickness(0, 12, 0, 0)));
        Motion.Enter(panel);
        return panel;
    }

    private void StartSummaryParse(FileView file, int sentences)
    {
        string key = "summary:" + file.Id;
        if (!_parsing.Add(key)) return;
        Task.Run(() => PreviewService.Analyze(file, sentences, CancellationToken.None)).ContinueWith(_ =>
            Dispatcher.BeginInvoke(() =>
            {
                _parsing.Remove(key);
                if (_openSummaries.Contains(file.Id) && IsVisible) DrawResults();
            }, DispatcherPriority.Background), TaskScheduler.Default);
    }

    private static StackPanel Message(string message)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new Icon { Kind = "i-info", Size = 16, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(Icon.ForegroundProperty, "Text2Brush");
        row.Children.Add(icon);
        TextBlock text = Build.Text(message, brush: "Text2Brush");
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxWidth = 620;
        text.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(text);
        return row;
    }

    private static HighlightSpec HighlightOf(string name, IReadOnlyList<string> terms)
    {
        var ranges = new List<(int Start, int Length)>();
        foreach (string term in terms)
        {
            if (term.Length == 0) continue;
            int from = 0;
            while (from < name.Length)
            {
                int at = name.IndexOf(term, from, StringComparison.OrdinalIgnoreCase);
                if (at < 0) break;
                ranges.Add((at, term.Length));
                from = at + term.Length;
            }
        }
        // Merge overlaps so the runs stay in order and never cross.
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<(int Start, int Length)>();
        foreach (var range in ranges)
        {
            if (merged.Count > 0 && range.Start <= merged[^1].Start + merged[^1].Length)
            {
                int end = Math.Max(merged[^1].Start + merged[^1].Length, range.Start + range.Length);
                merged[^1] = (merged[^1].Start, end - merged[^1].Start);
            }
            else merged.Add(range);
        }
        return new HighlightSpec(name, merged);
    }
}
