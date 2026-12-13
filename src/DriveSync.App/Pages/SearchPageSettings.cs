using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DriveSync.App.Controls;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;

namespace DriveSync.App.Pages;

/// <summary>
/// Settings → User search page (design page 30): the page title, tagline and search-box hint with a
/// live mini preview, the four switches, the result spacing and the Preview button. Every change is
/// saved at once and reaches the user search page immediately.
/// </summary>
public static class SearchPageSettings
{
    /// <summary>Builds the whole section. <paramref name="row"/> is the Settings page's row builder.</summary>
    public static Border[] Rows(Func<string, string, string, UIElement, Border> row, Func<UIElement, Border> rawRow)
    {
        var rows = new List<Border> { rawRow(WordingRow()) };

        rows.Add(row("i-sparkle", "Show summaries in results", "A one-line summary under each result, plus a Summary button.",
            Switch("Show summaries in results", Session.Page.ShowSummaries, on => Save(p => p.ShowSummaries = on))));
        rows.Add(row("i-folder", "Show folder location", "Shows where each file is, like Semester 7 › Cloud Computing.",
            Switch("Show folder location", Session.Page.ShowLocation, on => Save(p => p.ShowLocation = on))));
        rows.Add(row("i-filter", "Quick filter chips", "Documents, PDFs, Presentations and more under the search box.",
            Switch("Quick filter chips", Session.Page.ShowQuickFilters, on => Save(p => p.ShowQuickFilters = on))));
        rows.Add(row("i-history", "Recent searches", "Each person sees only their own.",
            Switch("Recent searches", Session.Page.ShowRecentSearches, on => Save(p => p.ShowRecentSearches = on))));
        rows.Add(row("i-outline", "Result spacing", "Compact fits more results on screen.", SpacingAndPreview()));
        return rows.ToArray();
    }

    private static void Save(Action<SearchPageConfig> change)
    {
        Session.Accounts.UpdateSearchPage(change);
        App.Host.RefreshUserSearchPage();
    }

    private static ToggleSwitch Switch(string label, bool value, Action<bool> changed)
    {
        var t = new ToggleSwitch { IsChecked = value };
        System.Windows.Automation.AutomationProperties.SetName(t, label);
        t.Checked += (_, _) => changed(true);
        t.Unchecked += (_, _) => changed(false);
        return t;
    }

    // ==================================================================
    // "What users see": the three text fields and the live mini preview
    // ==================================================================

    private static UIElement WordingRow()
    {
        SearchPageConfig page = Session.Page;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = new Icon { Kind = "i-search", Size = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        icon.SetResourceReference(Icon.ForegroundProperty, "Text2Brush");
        grid.Children.Add(icon);

        var body = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        body.Children.Add(Build.Text("What users see", weight: FontWeights.Medium));
        TextBlock sub = Build.Text("People with the User role get only this page. Change its wording and what each result shows.",
            size: 12, brush: "Text3Brush");
        sub.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(sub);

        // The mini preview updates as the fields are typed in.
        TextBlock previewTitle = Build.Text(page.Title, size: 26, weight: FontWeights.Bold);
        previewTitle.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        TextBlock previewTagline = Build.Text(page.Tagline, size: 12, brush: "Text3Brush");
        previewTagline.HorizontalAlignment = HorizontalAlignment.Center;
        previewTagline.TextAlignment = TextAlignment.Center;
        TextBlock previewHint = Build.Text(page.Placeholder, size: 12, brush: "Text3Brush", trim: true);

        var fields = new StackPanel { Margin = new Thickness(0, 14, 12, 0) };
        fields.Children.Add(Field("Page title", page.Title, 24, "DriveSync", value =>
        {
            previewTitle.Text = value;
            Save(p => p.Title = value);
        }));
        fields.Children.Add(Field("Tagline", page.Tagline, 60, "", value =>
        {
            previewTagline.Text = value;
            Save(p => p.Tagline = value);
        }));
        fields.Children.Add(Field("Search box hint", page.Placeholder, 60, "Search your files", value =>
        {
            previewHint.Text = value;
            Save(p => p.Placeholder = value);
        }));

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star), MinWidth = 180 });
        columns.Children.Add(fields);
        FrameworkElement preview = MiniPreview(previewTitle, previewTagline, previewHint);
        preview.Margin = new Thickness(0, 14, 0, 0);
        Grid.SetColumn(preview, 1);
        columns.Children.Add(preview);
        body.Children.Add(columns);

        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        return grid;
    }

    private static FrameworkElement Field(string label, string value, int maxLength, string fallback, Action<string> changed)
    {
        var block = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        block.Children.Add(Build.Text(label, size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6)));
        var box = new TextBox { Text = value, MaxLength = maxLength };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.TextChanged += (_, _) =>
        {
            // An empty field falls back to the design's default, as in the prototype.
            string text = box.Text.Trim();
            changed(text.Length > 0 ? text : fallback);
        };
        block.Children.Add(box);
        return block;
    }

    /// <summary>The .pv-frame mini preview: the logo, the title, the tagline and a mock search box.</summary>
    private static FrameworkElement MiniPreview(TextBlock title, TextBlock tagline, TextBlock hint)
    {
        var body = new StackPanel { Margin = new Thickness(16, 22, 16, 22), HorizontalAlignment = HorizontalAlignment.Center };

        var mark = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Logo.png")),
            Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        mark.Children.Add(logo);
        mark.Children.Add(title);
        body.Children.Add(mark);

        tagline.Margin = new Thickness(0, 10, 0, 10);
        body.Children.Add(tagline);

        var boxRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 0) };
        var glass = new Icon { Kind = "i-search", Size = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        glass.SetResourceReference(Icon.ForegroundProperty, "Text3Brush");
        boxRow.Children.Add(glass);
        boxRow.Children.Add(hint);
        var box = new Border { Child = boxRow, Height = 34, BorderThickness = new Thickness(1), Padding = new Thickness(12, 0, 12, 0) };
        PillShape.SetIsPill(box, true);
        box.SetResourceReference(Border.BackgroundProperty, "SearchBoxBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "Stroke2Brush");
        body.Children.Add(box);

        var frame = new Border { Child = body, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Top };
        frame.SetResourceReference(FrameworkElement.StyleProperty, "PreviewFrame");
        System.Windows.Automation.AutomationProperties.SetName(frame, "Preview of the user search page");
        return frame;
    }

    /// <summary>Comfortable / Compact, and the Preview button.</summary>
    private static UIElement SpacingAndPreview()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (compact, label) in new[] { (false, "Comfortable"), (true, "Compact") })
        {
            bool pick = compact;
            var b = new RadioButton { Content = label, GroupName = "result-spacing", IsChecked = Session.Page.Compact == compact };
            b.SetResourceReference(FrameworkElement.StyleProperty, "SegButton");
            b.Checked += (_, _) =>
            {
                if (Session.Page.Compact == pick) return;
                Save(p => p.Compact = pick);
            };
            segments.Children.Add(b);
        }
        var box = new Border { Child = segments };
        box.SetResourceReference(FrameworkElement.StyleProperty, "SegGroup");
        System.Windows.Automation.AutomationProperties.SetName(box, "Result spacing");
        row.Children.Add(box);

        UiButton preview = Build.Button("Preview", "i-eye", onClick: () => App.Host.PreviewUserPage());
        preview.Margin = new Thickness(10, 0, 0, 0);
        row.Children.Add(preview);
        return row;
    }
}
