using System.Windows;
using System.Windows.Controls;
using DriveSync.App.Controls;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Pages;

/// <summary>
/// Access &amp; roles (design page 29): three summary cards with live counts, the permission matrix
/// where only the Manager column can be changed, and the sign-up rules. Admins only.
/// </summary>
public sealed class AccessPage : UserControl, IPage
{
    private readonly StackPanel _body = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private LayoutBand _band = LayoutBand.Wide;

    public AccessPage()
    {
        _scroll.Content = new Border { Child = _body, Padding = new Thickness(32, 24, 32, 32) };
        Content = _scroll;
    }

    public void OnShown() => Render();
    public void OnDataChanged() { if (IsVisible) Render(); }
    public void OnTick() { }

    public void OnBand(LayoutBand band)
    {
        _band = band;
        if (_scroll.Content is Border b)
            b.Padding = band == LayoutBand.Tiny ? new Thickness(16, 16, 16, 24) : new Thickness(32, 24, 32, 32);
        if (IsVisible) Render();
    }

    // ==================================================================

    private void Render()
    {
        if (!Session.Can(Permissions.Access)) return;
        _body.Children.Clear();

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
        head.Children.Add(Build.Text("Access & roles", style: "H1"));
        head.Children.Add(Build.Text("What each kind of account can see. Users always get the search page only.",
            style: "Muted", margin: new Thickness(0, 4, 0, 0)));
        _body.Children.Add(head);

        _body.Children.Add(SummaryCards());
        _body.Children.Add(Matrix());
        _body.Children.Add(SignupRules());
    }

    // ---- the three cards ----

    private Grid SummaryCards()
    {
        IReadOnlyList<UserRecord> users = Session.Accounts.Users;
        int Count(AccessLevel level) => users.Count(u => Session.Accounts.LevelOf(u) == level);
        string[] managerDesignations = Session.Accounts.Designations
            .Where(d => d.AccessLevel == DesignationLevel.Manager).Select(d => d.Name).ToArray();

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        bool narrow = _band is LayoutBand.Narrow or LayoutBand.Tiny;
        (string Icon, string Title, string Text, int Count)[] cards =
        {
            ("i-key", "Admin", "Everything, including people, designations and this page.", Count(AccessLevel.Admin)),
            ("i-people", "Manager",
                "Management screens you allow below. Given by designations: " +
                (managerDesignations.Length > 0 ? string.Join(", ", managerDesignations) : "none yet") + ".",
                Count(AccessLevel.Manager)),
            ("i-search", "User", "A simple search page with filters and summaries. No indexing details or settings.", Count(AccessLevel.User)),
        };

        for (int i = 0; i < cards.Length; i++)
        {
            if (narrow) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            else grid.ColumnDefinitions.Add(new ColumnDefinition());

            var (icon, title, text, count) = cards[i];
            var body = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new Icon { Kind = icon, Size = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            TextBlock name = Build.Text(title, size: 16, weight: FontWeights.SemiBold);
            name.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
            titleRow.Children.Add(name);
            body.Children.Add(titleRow);
            TextBlock description = Build.Text(text, size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 6, 0, 0));
            description.TextWrapping = TextWrapping.Wrap;
            description.LineHeight = 19;
            body.Children.Add(description);
            body.Children.Add(Build.Text($"{count} {(count == 1 ? "person" : "people")}", size: 12, brush: "Text3Brush",
                margin: new Thickness(0, 10, 0, 0)));

            var card = new Border { Child = body, VerticalAlignment = VerticalAlignment.Stretch };
            card.SetResourceReference(FrameworkElement.StyleProperty, "Card");
            card.Margin = narrow
                ? new Thickness(0, 0, 0, i == cards.Length - 1 ? 0 : 12)
                : new Thickness(i == 0 ? 0 : 6, 0, i == cards.Length - 1 ? 0 : 6, 0);
            if (narrow) Grid.SetRow(card, i); else Grid.SetColumn(card, i);
            grid.Children.Add(card);
        }
        return grid;
    }

    // ---- the permission matrix ----

    private Border Matrix()
    {
        IReadOnlyDictionary<string, bool> manager = Session.Accounts.ManagerPermissions;
        var table = new Grid { MinWidth = 640 };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
        for (int i = 0; i < 3; i++) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        foreach (var (text, column) in new[] { ("PERMISSION", 0), ("ADMIN", 1), ("MANAGER", 2), ("USER", 3) })
        {
            TextBlock head = Build.Text(text, style: "TableHead");
            head.HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            head.Margin = new Thickness(column == 0 ? 16 : 0, 12, column == 0 ? 16 : 0, 12);
            Grid.SetColumn(head, column);
            table.Children.Add(head);
        }
        var headRule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
        headRule.SetResourceReference(Border.BackgroundProperty, "StrokeBrush");
        Grid.SetColumnSpan(headRule, 4);
        table.Children.Add(headRule);

        int row = 1;
        string group = "";
        var lastRows = new List<int>();
        foreach (Permission p in Permissions.All)
        {
            // A group heading row (Search, Management, People).
            if (p.Group != group)
            {
                group = p.Group;
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var heading = new Border { Child = Build.Text(group.ToUpperInvariant(), style: "TableHead") };
                heading.SetResourceReference(FrameworkElement.StyleProperty, "TableGroupRow");
                Grid.SetRow(heading, row);
                Grid.SetColumnSpan(heading, 4);
                table.Children.Add(heading);
                row++;
            }

            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new StackPanel { Margin = new Thickness(16, 12, 16, 12), VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(Build.Text(p.Label, weight: FontWeights.Medium));
            if (p.AdminOnly)
            {
                var lockIcon = new Icon { Kind = "i-lock", Size = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Fixed" };
                lockIcon.SetResourceReference(Icon.ForegroundProperty, "Text3Brush");
                titleRow.Children.Add(lockIcon);
            }
            label.Children.Add(titleRow);
            TextBlock description = Build.Text(p.Description, size: 12, brush: "Text3Brush");
            description.TextWrapping = TextWrapping.Wrap;
            label.Children.Add(description);
            Grid.SetRow(label, row);
            table.Children.Add(label);

            // Admin: always on and locked.
            PlaceToggle(table, row, 1, on: true, editable: false, $"{p.Label} for admins (always on)");
            // Manager: editable, except the always-on search rows and the admin-only row.
            bool managerOn = p.AlwaysOn || (!p.AdminOnly && manager.TryGetValue(p.Key, out bool v) && v);
            bool editable = !p.AlwaysOn && !p.AdminOnly;
            ToggleSwitch managerToggle = PlaceToggle(table, row, 2, managerOn, editable, $"{p.Label} for managers");
            if (editable)
            {
                Permission captured = p;
                managerToggle.Click += (_, _) =>
                {
                    bool now = managerToggle.IsChecked == true;
                    Session.Accounts.SetManagerPermission(captured.Key, now);
                    Ui.Toast(NoticeKind.Ok,
                        $"Managers {(now ? "can now" : "can no longer")} {captured.Label.ToLowerInvariant()}", ms: 2800);
                    Render();
                    App.Host.ReapplyAccess();
                };
            }
            // User: fixed to search and open.
            PlaceToggle(table, row, 3, p.AlwaysOn, editable: false, $"{p.Label} for users (fixed)");

            lastRows.Add(row);
            row++;
        }

        // A rule under every row but the last.
        for (int i = 0; i < lastRows.Count - 1; i++)
        {
            var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
            rule.SetResourceReference(Border.BackgroundProperty, "StrokeBrush");
            Grid.SetRow(rule, lastRows[i]);
            Grid.SetColumnSpan(rule, 4);
            table.Children.Add(rule);
        }

        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 16),
            ClipToBounds = true,
            Child = new ScrollViewer
            {
                Content = table,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
            },
        };
        card.SetResourceReference(FrameworkElement.StyleProperty, "CardFlush");
        return card;
    }

    private static ToggleSwitch PlaceToggle(Grid table, int row, int column, bool on, bool editable, string automationName)
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = on,
            IsEnabled = editable,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 12),
            Opacity = editable ? 1 : 0.4,
        };
        System.Windows.Automation.AutomationProperties.SetName(toggle, automationName);
        Grid.SetRow(toggle, row);
        Grid.SetColumn(toggle, column);
        table.Children.Add(toggle);
        return toggle;
    }

    // ---- sign-up rules ----

    private StackPanel SignupRules()
    {
        SignupRules rules = Session.Accounts.Signup;
        var group = new StackPanel();
        group.Children.Add(Build.Text("Sign-up rules", size: 14, weight: FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 8)));

        // Require a code for admin sign-ups, with the code field and New code.
        var codeControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (rules.RequireAdminCode)
        {
            var code = new TextBox { Text = rules.AdminCode, IsReadOnly = true, Width = 170, Height = 32 };
            code.SetResourceReference(FrameworkElement.StyleProperty, "InputMono");
            System.Windows.Automation.AutomationProperties.SetName(code, "Admin code");
            codeControls.Children.Add(code);
            UiButton copy = Build.IconButton("i-copy", "Copy", () => Ui.Copy(Session.Accounts.Signup.AdminCode, "Admin code"));
            copy.Margin = new Thickness(8, 0, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(copy, "Copy code");
            codeControls.Children.Add(copy);
            UiButton fresh = Build.Button("New code", small: true, onClick: () =>
            {
                Session.Accounts.NewAdminCode();
                Render();
                Ui.Toast(NoticeKind.Ok, "New admin code made", "The old code no longer works.", ms: 3000);
            });
            fresh.Margin = new Thickness(8, 0, 0, 0);
            codeControls.Children.Add(fresh);
        }
        var requireToggle = new ToggleSwitch { IsChecked = rules.RequireAdminCode, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(requireToggle, "Require a code for admin sign-ups");
        requireToggle.Click += (_, _) =>
        {
            Session.Accounts.SetRequireAdminCode(requireToggle.IsChecked == true);
            Render();
        };
        codeControls.Children.Add(requireToggle);

        group.Children.Add(SettingRow("i-key", "Require a code for admin sign-ups",
            "Stops anyone from making themselves an admin. Share the code only with people who should manage DriveSync.",
            codeControls, first: true, last: false));

        var askToggle = new ToggleSwitch { IsChecked = rules.AskForFileAccess, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(askToggle, "Ask new accounts for file access");
        askToggle.Click += (_, _) => Session.Accounts.SetAskForFileAccess(askToggle.IsChecked == true);
        group.Children.Add(SettingRow("i-folder-open", "Ask new accounts for file access",
            "Shows the “Allow Access to Your Files” step once, right after an account is created.",
            askToggle, first: false, last: true));

        return group;
    }

    /// <summary>The same settings row the Settings page uses, so the two match exactly.</summary>
    private static Border SettingRow(string icon, string title, string description, UIElement control, bool first, bool last)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glyph = new Icon { Kind = icon, Size = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(Icon.ForegroundProperty, "Text2Brush");
        grid.Children.Add(glyph);
        var text = new StackPanel { Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Build.Text(title, weight: FontWeights.Medium));
        TextBlock sub = Build.Text(description, size: 12, brush: "Text3Brush");
        sub.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(sub);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 2);
        grid.Children.Add(control);

        double top = first ? 12 : 8, bottom = last ? 12 : 8;
        var row = new Border
        {
            Child = grid,
            Padding = new Thickness(16, 14, 16, 14),
            MinHeight = 66,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(top, top, bottom, bottom),
            Margin = new Thickness(0, 0, 0, 3),
        };
        row.SetResourceReference(Border.BackgroundProperty, "LayerBrush");
        row.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        return row;
    }
}
