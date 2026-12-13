using System.Windows;
using System.Windows.Controls;
using DriveSync.App.Controls;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Dialogs;

/// <summary>
/// File access, from the account menu (design page 21): a status pill, the folders this person shared,
/// Remove access on each, and Share another folder, which restarts the flow at Choose folders.
/// </summary>
public static class FileAccessDialog
{
    public static void Show()
    {
        UserRecord? me = Session.Me;
        if (me == null) return;

        var frame = new DialogFrame(null, null);
        IReadOnlyList<FolderGrant> grants = Session.Accounts.GrantsOf(me.Id);

        var (kind, label) = me.FileAccess switch
        {
            FileAccessState.Granted => ("ok", "Access allowed"),
            FileAccessState.Denied => ("warn", "Windows didn't allow access"),
            FileAccessState.Pending => ("mut", "Not asked yet"),
            _ => ("mut", "Not shared yet"),
        };

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        TextBlock title = Build.Text("File access", style: "DialogTitle");
        title.Margin = new Thickness(0, 0, 12, 0);
        head.Children.Add(title);
        Pill pill = Build.Pill(kind, label);
        pill.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(pill);
        frame.Body.Children.Add(head);

        TextBlock description = Build.Text(
            "These are the folders on this device that DriveSync can read for your searches. " +
            "Removing one takes its files out of your results straight away.", style: "Muted");
        description.TextWrapping = TextWrapping.Wrap;
        description.Margin = new Thickness(0, 0, 0, 16);
        description.LineHeight = 20;
        frame.Body.Children.Add(description);

        if (grants.Count > 0)
        {
            var list = new StackPanel();
            for (int i = 0; i < grants.Count; i++)
            {
                string path = grants[i].FolderPath;
                var row = new Grid { Margin = new Thickness(0, 0, 0, i == grants.Count - 1 ? 0 : 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var glyph = new Icon { Kind = "i-folder", Size = 16, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                glyph.SetResourceReference(Icon.ForegroundProperty, "AccentBrush");
                row.Children.Add(glyph);
                TextBlock text = Build.Mono(path, 12, "Text2Brush", trim: false);
                text.TextWrapping = TextWrapping.Wrap;
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                UiButton remove = Build.Button("Remove access", small: true, onClick: () => RemoveAccess(me, path, frame));
                remove.Margin = new Thickness(12, 0, 0, 0);
                System.Windows.Automation.AutomationProperties.SetName(remove, $"Remove access to {path}");
                Grid.SetColumn(remove, 2);
                row.Children.Add(remove);
                list.Children.Add(row);
            }
            var box = new Border { Child = list };
            box.SetResourceReference(FrameworkElement.StyleProperty, "PermissionList");
            frame.Body.Children.Add(box);
        }
        else
        {
            frame.Body.Children.Add(new EmptyState
            {
                Icon = "i-folder-open",
                Title = "",
                Message = "You haven't shared any folders. Search still covers files your organisation shares with DriveSync.",
                MinHeight = 140,
            });
        }

        frame.AddButton("Close", click: frame.Close);
        frame.AddButton(grants.Count > 0 ? "Share another folder" : "Allow access", ButtonVariant.Primary, "i-folder-add", () =>
        {
            frame.Close();
            FileAccessFlow.StartAtFolders(me);
        }, autofocus: true);
        frame.Show(label: "File access");
    }

    private static void RemoveAccess(UserRecord me, string path, DialogFrame frame)
    {
        Session.Accounts.RemoveGrant(me, path);
        App.Service.RemoveSharedFolder(me.Id, path);
        Ui.Toast(NoticeKind.Ok, "Access removed",
            $"DriveSync no longer reads {Path.GetFileName(path.TrimEnd('\\'))}.", ms: 3000);
        frame.Close();
        App.Host.RefreshUserSearchPage();
        Show();
    }
}
