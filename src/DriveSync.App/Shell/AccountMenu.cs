using System.Windows;
using System.Windows.Controls;
using DriveSync.App.Controls;
using DriveSync.App.Dialogs;
using DriveSync.Core.Accounts;

namespace DriveSync.App.Shell;

/// <summary>
/// The account menu behind the avatar in the title bar (design pages 20 and 32). Its header shows the
/// full name, the email and a role pill; a User gets File access, Keyboard shortcuts and Sign out,
/// while admins and managers also get the preview and (with the settings permission) Settings.
/// </summary>
public static class AccountMenu
{
    public static void Show(FrameworkElement anchor)
    {
        UserRecord? me = Session.Me;
        if (me == null) return;
        if (FluentMenu.IsOpenFor(anchor)) { FluentMenu.Close(); return; }

        var entries = new List<MenuEntry>
        {
            new() { Label = "File access", Icon = "i-folder-open", Action = FileAccessDialog.Show },
        };

        if (Session.Accounts.PreviewingUserPage)
        {
            entries.Add(new MenuEntry { Label = "Back to admin", Icon = "i-chev-r", Action = () => App.Host.StopPreviewingUserPage() });
        }
        else if (Session.Mode == ShellMode.Staff && Session.Can(Permissions.Settings))
        {
            entries.Add(new MenuEntry { Label = "Preview the user search page", Icon = "i-eye", Action = () => App.Host.PreviewUserPage() });
        }

        if (Session.Mode == ShellMode.Staff && Session.Can(Permissions.Settings))
            entries.Add(new MenuEntry { Label = "Settings", Icon = "i-gear", Kbd = "Ctrl+,", Action = () => App.Host.Navigate("preferences") });

        entries.Add(new MenuEntry { Label = "Keyboard shortcuts", Icon = "i-keyboard", Kbd = "?", Action = ShortcutsDialog.Show });
        entries.Add(MenuEntry.Separator);
        entries.Add(new MenuEntry { Label = "Sign out", Icon = "i-signout", Action = () => App.Host.SignOut() });

        FluentMenu.Show(anchor, entries, minWidth: 260, header: Header(me));
    }

    /// <summary>The .acct-head block: avatar, name, email and the role pill.</summary>
    private static FrameworkElement Header(UserRecord me)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        Avatar avatar = Avatar.For(me, 44);
        avatar.Margin = new Thickness(0, 0, 12, 0);
        avatar.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(avatar);

        var text = new StackPanel();
        TextBlock name = Build.Text(me.FullName, weight: FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(name);
        TextBlock email = Build.Text(me.Email, size: 12, brush: "Text3Brush");
        email.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(email);
        Pill pill = Build.Pill(Session.LevelPillKind(Session.Level), Session.RoleLabel(me));
        pill.HorizontalAlignment = HorizontalAlignment.Left;
        pill.Margin = new Thickness(0, 6, 0, 0);
        text.Children.Add(pill);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var head = new Border
        {
            Padding = new Thickness(10, 10, 10, 12),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 0, 0, 4),
            Child = row,
        };
        head.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        return head;
    }
}
