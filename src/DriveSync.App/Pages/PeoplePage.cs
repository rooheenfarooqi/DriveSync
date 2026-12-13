using System.Windows;
using System.Windows.Controls;
using DriveSync.App.Controls;
using DriveSync.App.Dialogs;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Pages;

/// <summary>
/// People (design pages 25, 26 and 33): every account with its designation, access level, file-access
/// state, last active time and status. Add, edit, turn off and delete need the "Add, edit and disable
/// people" permission; a manager with only "View people" sees the read-only info bar and no actions.
/// </summary>
public sealed class PeoplePage : UserControl, IPage
{
    private readonly StackPanel _body = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly TextBox _search = new();
    private string _query = "";
    private string _filter = "all";
    private LayoutBand _band = LayoutBand.Wide;

    public PeoplePage()
    {
        _search.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        _search.Height = 32;
        _search.Width = 240;
        Field.SetPlaceholder(_search, "Search by name, email or designation");
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search people");
        _search.TextChanged += (_, _) =>
        {
            _query = _search.Text;
            DrawTable();
        };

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
        _search.Width = band is LayoutBand.Narrow or LayoutBand.Tiny ? double.NaN : 240;
    }

    // ==================================================================

    private Border? _tableHost;

    private void Render()
    {
        if (!Session.Can(Permissions.UsersView)) return;
        bool canManage = Session.Can(Permissions.UsersManage);
        _body.Children.Clear();

        // ---- header ----
        var head = new Grid { Margin = new Thickness(0, 0, 0, 20) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(Build.Text("People", style: "H1"));
        TextBlock sub = Build.Text("Everyone who can sign in to DriveSync, what they can see, and whether they've shared their folders.",
            style: "Muted", margin: new Thickness(0, 4, 0, 0));
        titles.Children.Add(sub);
        head.Children.Add(titles);
        if (canManage)
        {
            UiButton add = Build.Button("Add person", "i-plus", ButtonVariant.Primary, onClick: () => PersonDialog.Add(Render));
            add.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(add, 1);
            head.Children.Add(add);
        }
        _body.Children.Add(head);

        // ---- read-only note for a manager without "Add, edit and disable people" ----
        if (!canManage)
        {
            Border bar = Build.Infobar("info", "i-info",
                Build.Text("You can view people. Ask an admin to add someone or change their access.", brush: "TextBrush"));
            bar.Margin = new Thickness(0, 0, 0, 16);
            _body.Children.Add(bar);
        }

        // ---- toolbar: search box and the All / Admins / Managers / Users segments ----
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        // The box is a field so typing keeps focus and the caret across re-renders; detach it first.
        if (_search.Parent is Panel owner) owner.Children.Remove(_search);
        _search.Margin = new Thickness(0, 0, 10, 6);
        toolbar.Children.Add(_search);
        toolbar.Children.Add(FilterSegments());
        _body.Children.Add(toolbar);

        _tableHost = new Border { Margin = new Thickness(0, 0, 0, 10) };
        _tableHost.SetResourceReference(FrameworkElement.StyleProperty, "CardFlush");
        _tableHost.ClipToBounds = true;
        _body.Children.Add(_tableHost);
        AddExampleAccountNote();
        DrawTable();
    }

    /// <summary>
    /// The design's footnote about the prototype's example accounts. A release ships none of them, so
    /// the line only appears in a DEBUG run that was started with DRIVESYNC_DEMO_ACCOUNTS=1.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private void AddExampleAccountNote()
    {
        if (Environment.GetEnvironmentVariable("DRIVESYNC_DEMO_ACCOUNTS") != "1") return;
        var line = new TextBlock { Margin = new Thickness(0, 10, 0, 0), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, "Text3Brush");
        line.Inlines.Add(new System.Windows.Documents.Run("Accounts marked as examples were created for the prototype. Example password: "));
        var password = new System.Windows.Documents.Run("demo1234");
        password.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontMono");
        line.Inlines.Add(password);
        line.Inlines.Add(new System.Windows.Documents.Run("."));
        _body.Children.Add(line);
    }

    private Border FilterSegments()
    {
        IReadOnlyList<UserRecord> all = Session.Accounts.Users;
        int admins = all.Count(u => Session.Accounts.LevelOf(u) == AccessLevel.Admin);
        int managers = all.Count(u => Session.Accounts.LevelOf(u) == AccessLevel.Manager);
        int users = all.Count(u => Session.Accounts.LevelOf(u) == AccessLevel.User);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, label) in new[]
                 {
                     ("all", $"All {all.Count}"), ("admin", $"Admins {admins}"),
                     ("manager", $"Managers {managers}"), ("user", $"Users {users}"),
                 })
        {
            string pick = key;
            var b = new RadioButton { Content = label, GroupName = "people-filter", IsChecked = _filter == key };
            b.SetResourceReference(FrameworkElement.StyleProperty, "SegButton");
            b.Checked += (_, _) =>
            {
                if (_filter == pick) return;
                _filter = pick;
                DrawTable();
            };
            row.Children.Add(b);
        }
        var box = new Border { Child = row, Margin = new Thickness(0, 0, 0, 6) };
        box.SetResourceReference(FrameworkElement.StyleProperty, "SegGroup");
        System.Windows.Automation.AutomationProperties.SetName(box, "Filter by access level");
        return box;
    }

    // ==================================================================
    // The table
    // ==================================================================

    private void DrawTable()
    {
        if (_tableHost == null) return;
        bool canManage = Session.Can(Permissions.UsersManage);
        UserRecord? self = Session.Me;
        string q = _query.Trim().ToLowerInvariant();

        List<UserRecord> list = Session.Accounts.Users
            .Where(u => _filter == "all" || Session.Accounts.LevelOf(u).ToString().Equals(_filter, StringComparison.OrdinalIgnoreCase))
            .Where(u => q.Length == 0 ||
                        (u.FullName + " " + u.Email + " " + Session.RoleLabel(u)).ToLowerInvariant().Contains(q))
            .ToList();

        var table = new Grid { MinWidth = 860 };
        foreach (double width in new[] { 2.4, 1.2, 1.0, 1.3, 1.0, 0.9 })
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
        if (canManage) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        string[] headers = { "PERSON", "DESIGNATION", "ACCESS LEVEL", "FILE ACCESS", "LAST ACTIVE", "STATUS" };
        for (int c = 0; c < headers.Length; c++)
        {
            TextBlock head = Build.Text(headers[c], style: "TableHead");
            head.Margin = new Thickness(c == 0 ? 16 : 0, 12, 16, 12);
            Grid.SetColumn(head, c);
            table.Children.Add(head);
        }
        if (canManage)
        {
            TextBlock actions = Build.Text("ACTIONS", style: "TableHead");
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            actions.Margin = new Thickness(0, 12, 16, 12);
            Grid.SetColumn(actions, headers.Length);
            table.Children.Add(actions);
        }
        var headRule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
        headRule.SetResourceReference(Border.BackgroundProperty, "StrokeBrush");
        Grid.SetColumnSpan(headRule, table.ColumnDefinitions.Count);
        table.Children.Add(headRule);

        if (list.Count == 0)
        {
            table.RowDefinitions.Add(new RowDefinition());
            var empty = new EmptyState
            {
                Icon = "i-people",
                Title = "",
                Message = _query.Trim().Length > 0 ? $"No one matches “{_query.Trim()}”." : "No one matches this filter.",
                MinHeight = 160,
            };
            Grid.SetRow(empty, 1);
            Grid.SetColumnSpan(empty, table.ColumnDefinitions.Count);
            table.Children.Add(empty);
        }

        for (int i = 0; i < list.Count; i++)
        {
            UserRecord u = list[i];
            int row = i + 1;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Person: avatar, name (with the "You" tag) and email.
            var person = new Grid { Margin = new Thickness(16, 12, 16, 12) };
            person.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            person.ColumnDefinitions.Add(new ColumnDefinition());
            Avatar avatar = Avatar.For(u);
            avatar.Margin = new Thickness(0, 0, 12, 0);
            person.Children.Add(avatar);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock name = Build.Text(u.FullName, weight: FontWeights.SemiBold, trim: true);
            nameRow.Children.Add(name);
            if (u.Id == self?.Id) nameRow.Children.Add(YouTag());
            names.Children.Add(nameRow);
            TextBlock email = Build.Text(u.Email, size: 12, brush: "Text3Brush", trim: true);
            names.Children.Add(email);
            Grid.SetColumn(names, 1);
            person.Children.Add(names);
            Place(table, person, row, 0);

            // Designation: "—" for admins.
            Place(table, u.Role == UserRole.Admin
                ? Build.Text("—", brush: "Text3Brush")
                : Build.Text(Session.Accounts.DesignationOf(u)?.Name ?? "Not set", trim: true), row, 1);

            AccessLevel level = Session.Accounts.LevelOf(u);
            Place(table, Build.Pill(Session.LevelPillKind(level), level.ToString()), row, 2);
            Place(table, AccessPill(u), row, 3);
            Place(table, Build.Text(Fmt.Rel(u.LastActiveAt), brush: "Text2Brush"), row, 4);
            Place(table, u.Status == UserStatus.Active ? Build.Pill("ok", "Active") : Build.Pill("err", "Turned off"), row, 5);

            if (canManage)
            {
                bool isSelf = u.Id == self?.Id;
                var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                UiButton edit = Build.IconButton("i-edit", "Edit", () => PersonDialog.Edit(u, Render));
                System.Windows.Automation.AutomationProperties.SetName(edit, "Edit " + u.FullName);
                actions.Children.Add(edit);

                bool on = u.Status == UserStatus.Active;
                UiButton toggle = Build.IconButton(on ? "i-pause" : "i-play", on ? "Turn off account" : "Turn on account", () => Toggle(u));
                toggle.Margin = new Thickness(6, 0, 0, 0);
                // Turning off your own account is disabled, as in the design.
                toggle.IsEnabled = !isSelf;
                System.Windows.Automation.AutomationProperties.SetName(toggle, (on ? "Turn off " : "Turn on ") + u.FullName);
                actions.Children.Add(toggle);

                UiButton remove = Build.IconButton("i-trash", "Delete", () => Delete(u));
                remove.Margin = new Thickness(6, 0, 0, 0);
                remove.IsEnabled = !isSelf;
                System.Windows.Automation.AutomationProperties.SetName(remove, "Delete " + u.FullName);
                actions.Children.Add(remove);

                actions.Margin = new Thickness(0, 12, 16, 12);
                Place(table, actions, row, 6);
            }

            if (i < list.Count - 1)
            {
                var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
                rule.SetResourceReference(Border.BackgroundProperty, "StrokeBrush");
                Grid.SetRow(rule, row);
                Grid.SetColumnSpan(rule, table.ColumnDefinitions.Count);
                table.Children.Add(rule);
            }
        }

        _tableHost.Child = new ScrollViewer
        {
            Content = table,
            HorizontalScrollBarVisibility = _band is LayoutBand.Wide ? ScrollBarVisibility.Auto : ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
    }

    private static void Place(Grid table, FrameworkElement element, int row, int column)
    {
        if (element.Margin == default) element.Margin = new Thickness(0, 12, 16, 12);
        element.VerticalAlignment = VerticalAlignment.Center;
        if (element is Pill or TextBlock) element.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        table.Children.Add(element);
    }

    private static Border YouTag()
    {
        TextBlock text = Build.Text("You", size: 10.5, weight: FontWeights.Bold, brush: "AccentBrush");
        var tag = new Border { Child = text, Padding = new Thickness(6, 1, 6, 1), CornerRadius = new CornerRadius(4), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        tag.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        return tag;
    }

    private static Pill AccessPill(UserRecord u) => u.FileAccess switch
    {
        FileAccessState.Granted => Build.Pill("ok", "Allowed"),
        FileAccessState.Skipped => Build.Pill("mut", "Not now"),
        FileAccessState.Denied => Build.Pill("warn", "Denied in Windows"),
        _ => Build.Pill("mut", "Not asked yet"),
    };

    // ==================================================================
    // Actions
    // ==================================================================

    private void Toggle(UserRecord u)
    {
        try
        {
            UserStatus status = Session.Accounts.TogglePerson(u.Id);
            Render();
            Ui.Toast(status == UserStatus.Active ? NoticeKind.Ok : NoticeKind.Warn,
                $"{u.FullName} {(status == UserStatus.Active ? "can sign in again" : "can no longer sign in")}", ms: 3000);
        }
        catch (InvalidOperationException ex)
        {
            Ui.Toast(NoticeKind.Err, "Can't turn off the last admin", ex.Message);
        }
        catch (PermissionDeniedException ex)
        {
            Ui.Toast(NoticeKind.Err, "Not allowed", ex.Message);
        }
    }

    private void Delete(UserRecord u)
    {
        if (u.Role == UserRole.Admin && u.Status == UserStatus.Active && Session.Accounts.ActiveAdminCount <= 1)
        {
            Ui.Toast(NoticeKind.Err, "Can't delete the last admin", "Make someone else an admin first.");
            return;
        }
        ConfirmDialog.Show(new ConfirmDialog.Options
        {
            Title = $"Delete {u.FullName}'s account?",
            Description = "They won't be able to sign in, and the folders they shared stop appearing in search. " +
                          "Their files on their device aren't touched.",
            ConfirmLabel = "Delete account",
            ConfirmIcon = "i-trash",
            Variant = ButtonVariant.Danger,
            OnConfirm = () => DoDelete(u),
        });
    }

    /// <summary>
    /// Deletes the account and takes its shared folders out of search. Undo puts both back; the delete
    /// is only final once the toast has gone, about seven seconds later.
    /// </summary>
    private void DoDelete(UserRecord u)
    {
        IReadOnlyList<FolderGrant> grants = Session.Accounts.GrantsOf(u.Id);
        try
        {
            Session.Accounts.DeletePerson(u.Id);
        }
        catch (Exception ex) when (ex is InvalidOperationException or PermissionDeniedException)
        {
            Ui.Toast(NoticeKind.Err, "Can't delete this account", ex.Message);
            return;
        }
        App.Service.RemoveFoldersOwnedBy(u.Id);
        Render();

        // Undo is offered for about seven seconds; after that the deletion stands.
        Ui.Toast(NoticeKind.Ok, $"{u.FullName}'s account deleted", "", "Undo", () =>
        {
            UserRecord restored = Session.Accounts.RestorePerson(u, grants);
            if (grants.Count > 0)
                App.Service.RestoreFoldersOwnedBy(restored.Id, restored.FirstName, grants.Select(g => g.FolderPath).ToList());
            Render();
            Ui.Toast(NoticeKind.Ok, $"{u.FullName}'s account is back", ms: 2600);
        }, ms: 7000);
    }
}
