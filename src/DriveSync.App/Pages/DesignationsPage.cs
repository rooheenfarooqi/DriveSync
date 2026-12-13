using System.Windows;
using System.Windows.Controls;
using DriveSync.App.Controls;
using DriveSync.App.Dialogs;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Pages;

/// <summary>
/// Designations (design pages 27 and 28): the job titles people pick when they sign up. Each one can
/// give User or Manager access, and the five DriveSync ships with are marked "Sample" until an admin
/// replaces them with the organisation's approved list.
/// </summary>
public sealed class DesignationsPage : UserControl, IPage
{
    private readonly StackPanel _body = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private DesignationLevel _newLevel = DesignationLevel.User;
    private LayoutBand _band = LayoutBand.Wide;

    public DesignationsPage()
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
        if (!Session.Can(Permissions.Designations)) return;
        _body.Children.Clear();
        IReadOnlyList<DesignationRecord> designations = Session.Accounts.Designations;
        int samples = designations.Count(d => !d.IsApproved);

        // ---- header ----
        var head = new Grid { Margin = new Thickness(0, 0, 0, 20) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(Build.Text("Designations", style: "H1"));
        titles.Children.Add(Build.Text("The job titles people pick when they sign up. A designation can give manager access.",
            style: "Muted", margin: new Thickness(0, 4, 0, 0)));
        head.Children.Add(titles);
        UiButton replace = Build.Button("Replace list", "i-refresh", onClick: () => ReplaceDesignationsDialog.Show(Render));
        replace.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(replace, 1);
        head.Children.Add(replace);
        _body.Children.Add(head);

        // ---- the "still samples" warning ----
        if (samples > 0)
        {
            UiButton bar = Build.Button("Replace list", small: true, onClick: () => ReplaceDesignationsDialog.Show(Render));
            Border warning = Build.Infobar("warn", "i-info",
                Build.Text($"{samples} of these are sample designations. Replace them with your organisation's approved list when it's ready.",
                    brush: "WarnTextBrush"), bar);
            warning.Margin = new Thickness(0, 0, 0, 16);
            _body.Children.Add(warning);
        }

        // ---- the table beside the "Add a designation" card ----
        var layout = new Grid();
        bool narrow = _band is LayoutBand.Narrow or LayoutBand.Tiny;
        if (narrow)
        {
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        Border table = Table(designations);
        FrameworkElement addCard = AddCard();
        if (narrow)
        {
            table.Margin = new Thickness(0, 0, 0, 16);
            layout.Children.Add(table);
            Grid.SetRow(addCard, 1);
            layout.Children.Add(addCard);
        }
        else
        {
            layout.Children.Add(table);
            Grid.SetColumn(addCard, 2);
            layout.Children.Add(addCard);
        }
        _body.Children.Add(layout);
    }

    private Border Table(IReadOnlyList<DesignationRecord> designations)
    {
        var table = new Grid { MinWidth = 520 };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        foreach (var (text, column, right) in new[]
                 {
                     ("DESIGNATION", 0, false), ("ACCESS LEVEL", 1, false), ("PEOPLE", 2, true), ("ACTIONS", 3, true),
                 })
        {
            TextBlock head = Build.Text(text, style: "TableHead");
            head.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            head.Margin = new Thickness(column == 0 ? 16 : 0, 12, 16, 12);
            Grid.SetColumn(head, column);
            table.Children.Add(head);
        }
        var headRule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
        headRule.SetResourceReference(Border.BackgroundProperty, "StrokeBrush");
        Grid.SetColumnSpan(headRule, 4);
        table.Children.Add(headRule);

        for (int i = 0; i < designations.Count; i++)
        {
            DesignationRecord d = designations[i];
            int row = i + 1;
            int people = Session.Accounts.PeopleWithDesignation(d.Id);
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 12, 16, 12), VerticalAlignment = VerticalAlignment.Center };
            nameRow.Children.Add(Build.Text(d.Name, weight: FontWeights.SemiBold));
            Pill tag = d.IsApproved ? Build.Pill("ok", "Approved") : Build.Pill("mut", "Sample");
            tag.Margin = new Thickness(6, 0, 0, 0);
            nameRow.Children.Add(tag);
            Grid.SetRow(nameRow, row);
            table.Children.Add(nameRow);

            // Changing the level applies at once and says how many people are affected.
            var level = new DropDown { Margin = new Thickness(0, 10, 16, 10), HorizontalAlignment = HorizontalAlignment.Left };
            level.SetOptions(new[]
            {
                new DropOption(DesignationLevel.User, "User · search only"),
                new DropOption(DesignationLevel.Manager, "Manager · management screens"),
            }, d.AccessLevel);
            System.Windows.Automation.AutomationProperties.SetName(level, $"Access level for {d.Name}");
            DesignationRecord captured = d;
            int affected = people;
            level.Changed += v =>
            {
                var picked = (DesignationLevel)v;
                Session.Accounts.SetDesignationLevel(captured.Id, picked);
                Ui.Toast(NoticeKind.Ok, $"{captured.Name} now has {(picked == DesignationLevel.Manager ? "manager" : "user")} access",
                    affected > 0 ? $"{affected} {(affected == 1 ? "person is" : "people are")} affected." : "", ms: 3200);
                Render();
                App.Host.ReapplyAccess();
            };
            Grid.SetRow(level, row);
            Grid.SetColumn(level, 1);
            table.Children.Add(level);

            TextBlock count = Build.Text(people.ToString(), margin: new Thickness(0, 12, 16, 12));
            count.HorizontalAlignment = HorizontalAlignment.Right;
            count.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
            Grid.SetRow(count, row);
            Grid.SetColumn(count, 2);
            table.Children.Add(count);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 16, 12) };
            UiButton up = Build.IconButton("i-chev", "Move up", () => { Session.Accounts.MoveDesignationUp(captured.Id); Render(); });
            up.IsEnabled = i > 0;
            // The chevron points down by default, so it is turned over for "Move up".
            up.RenderTransformOrigin = new Point(0.5, 0.5);
            up.RenderTransform = new System.Windows.Media.RotateTransform(180);
            System.Windows.Automation.AutomationProperties.SetName(up, "Move " + d.Name + " up");
            actions.Children.Add(up);
            UiButton rename = Build.IconButton("i-edit", "Rename", () => DesignationDialogs.Rename(captured, Render));
            rename.Margin = new Thickness(6, 0, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(rename, "Rename " + d.Name);
            actions.Children.Add(rename);
            UiButton remove = Build.IconButton("i-trash", people > 0 ? "In use" : "Delete", () => Delete(captured));
            remove.Margin = new Thickness(6, 0, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(remove, "Delete " + d.Name);
            actions.Children.Add(remove);
            Grid.SetRow(actions, row);
            Grid.SetColumn(actions, 3);
            table.Children.Add(actions);

            if (i < designations.Count - 1)
            {
                var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
                rule.SetResourceReference(Border.BackgroundProperty, "StrokeBrush");
                Grid.SetRow(rule, row);
                Grid.SetColumnSpan(rule, 4);
                table.Children.Add(rule);
            }
        }

        var card = new Border
        {
            Child = new ScrollViewer
            {
                Content = table,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
            },
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Top,
        };
        card.SetResourceReference(FrameworkElement.StyleProperty, "CardFlush");
        return card;
    }

    private FrameworkElement AddCard()
    {
        var body = new StackPanel();
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        title.Children.Add(new Icon { Kind = "i-plus", Size = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(Build.Text("Add a designation", style: "SectionTitle"));
        body.Children.Add(title);

        var name = new TextBox();
        name.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        Field.SetPlaceholder(name, "For example, Team Lead");
        System.Windows.Automation.AutomationProperties.SetName(name, "Designation name");
        var hint = new TextBlock { Margin = new Thickness(0, 4, 0, 12) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "Hint");
        body.Children.Add(Build.Text("Name", size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6)));
        body.Children.Add(name);
        body.Children.Add(hint);

        body.Children.Add(Build.Text("Access level", size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6)));
        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        _newLevel = DesignationLevel.User;
        foreach (var (value, label) in new[] { (DesignationLevel.User, "User"), (DesignationLevel.Manager, "Manager") })
        {
            DesignationLevel pick = value;
            var b = new RadioButton { Content = label, GroupName = "new-designation-level", IsChecked = value == DesignationLevel.User };
            b.SetResourceReference(FrameworkElement.StyleProperty, "SegButton");
            b.Checked += (_, _) => _newLevel = pick;
            segments.Children.Add(b);
        }
        var segBox = new Border { Child = segments };
        segBox.SetResourceReference(FrameworkElement.StyleProperty, "SegGroup");
        System.Windows.Automation.AutomationProperties.SetName(segBox, "Access level");
        body.Children.Add(segBox);
        TextBlock segHint = Build.Text("Managers see the screens ticked in Access & roles.", size: 12, brush: "Text3Brush",
            margin: new Thickness(0, 4, 0, 12));
        segHint.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(segHint);

        void Add()
        {
            string value = name.Text.Trim();
            if (value.Length == 0)
            {
                hint.Tag = "err";
                hint.Text = "Enter a name.";
                Field.SetIsInvalid(name, true);
                return;
            }
            if (Session.Accounts.Designations.Any(d => d.Name.Equals(value, StringComparison.OrdinalIgnoreCase)))
            {
                hint.Tag = "err";
                hint.Text = $"“{value}” already exists.";
                Field.SetIsInvalid(name, true);
                return;
            }
            Field.SetIsInvalid(name, false);
            Session.Accounts.AddDesignation(value, _newLevel);
            Ui.Toast(NoticeKind.Ok, $"{value} added", ms: 2400);
            Render();
        }

        UiButton add = Build.Button("Add designation", "i-plus", ButtonVariant.Primary, onClick: Add);
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.HorizontalContentAlignment = HorizontalAlignment.Center;
        body.Children.Add(add);
        name.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Add(); } };

        TextBlock note = Build.Text("New designations appear on the sign-up form straight away, in the order shown here.",
            size: 12, brush: "Text3Brush", margin: new Thickness(0, 14, 0, 0));
        note.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(note);

        var card = new Border { Child = body, VerticalAlignment = VerticalAlignment.Top };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Card");
        return card;
    }

    private void Delete(DesignationRecord d)
    {
        int people = Session.Accounts.PeopleWithDesignation(d.Id);
        if (people > 0)
        {
            Ui.Toast(NoticeKind.Warn, $"{d.Name} is in use",
                $"Give the {people} {(people == 1 ? "person" : "people")} with this designation a different one in People, then delete it.",
                "Open People", () => App.Host.Navigate("users"), ms: 6000);
            return;
        }
        if (Session.Accounts.Designations.Count <= 1)
        {
            Ui.Toast(NoticeKind.Err, "Keep at least one designation", "Users need one to choose from when they sign up.");
            return;
        }

        int position = Session.Accounts.Designations.ToList().FindIndex(x => x.Id == d.Id);
        try
        {
            Session.Accounts.DeleteDesignation(d.Id);
        }
        catch (Exception ex) when (ex is InvalidOperationException or PermissionDeniedException)
        {
            Ui.Toast(NoticeKind.Err, "Can't delete this designation", ex.Message);
            return;
        }
        Render();
        Ui.Toast(NoticeKind.Ok, $"{d.Name} deleted", "", "Undo", () =>
        {
            Session.Accounts.RestoreDesignation(d, position);
            Render();
        }, ms: 6000);
    }
}
