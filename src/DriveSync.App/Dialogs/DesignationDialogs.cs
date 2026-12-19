using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveSync.App.Controls;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Dialogs;

/// <summary>Rename designation: a unique name and the "Officially approved" tick.</summary>
public static class DesignationDialogs
{
    public static void Rename(DesignationRecord designation, Action onSaved)
    {
        var frame = new DialogFrame("Rename designation", "Everyone with this designation keeps it under the new name.");

        var name = new TextBox { Text = designation.Name, Tag = "autofocus" };
        name.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        System.Windows.Automation.AutomationProperties.SetName(name, "Name");
        var hint = new TextBlock { Margin = new Thickness(0, 4, 0, 0) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "Hint");
        frame.Body.Children.Add(Build.Text("Name", size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6)));
        frame.Body.Children.Add(name);
        frame.Body.Children.Add(hint);

        var approved = new CheckBox { Content = "Officially approved", IsChecked = designation.IsApproved, Margin = new Thickness(0, 14, 0, 0) };
        approved.SetResourceReference(FrameworkElement.StyleProperty, "Check");
        frame.Body.Children.Add(approved);

        void Save()
        {
            string value = name.Text.Trim();
            if (value.Length == 0)
            {
                hint.Tag = "err";
                hint.Text = "Enter a name.";
                Field.SetIsInvalid(name, true);
                return;
            }
            if (Session.Accounts.Designations.Any(d => d.Id != designation.Id && d.Name.Equals(value, StringComparison.OrdinalIgnoreCase)))
            {
                hint.Tag = "err";
                hint.Text = "Another designation already has this name.";
                Field.SetIsInvalid(name, true);
                return;
            }
            Session.Accounts.RenameDesignation(designation.Id, value, approved.IsChecked == true);
            frame.Close();
            onSaved();
        }

        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
        frame.AddButton("Cancel", click: frame.Close);
        frame.AddButton("Save", ButtonVariant.Primary, click: Save);
        frame.Show(label: "Rename designation");
    }
}

/// <summary>
/// Replace designations (design page 28): one per line, a trailing * for manager access. Names that
/// already exist keep their id, everything listed becomes approved, and designations people are still
/// using are kept — the toast names them.
/// </summary>
public static class ReplaceDesignationsDialog
{
    public static void Show(Action onSaved)
    {
        var frame = new DialogFrame("Replace designations", null);

        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16), LineHeight = 20 };
        description.SetResourceReference(TextBlock.ForegroundProperty, "Text2Brush");
        description.Inlines.Add(new System.Windows.Documents.Run("Paste your organisation's approved designations, one per line. Add "));
        var star = new System.Windows.Documents.Run("*");
        star.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontMono");
        description.Inlines.Add(star);
        description.Inlines.Add(new System.Windows.Documents.Run(" after a name to give it manager access. Designations people are using now are kept."));
        frame.Body.Children.Add(description);

        string current = string.Join(Environment.NewLine,
            Session.Accounts.Designations.Select(d => d.Name + (d.AccessLevel == DesignationLevel.Manager ? " *" : "")));
        var text = new TextBox { Text = current, Tag = "autofocus", TextWrapping = TextWrapping.NoWrap };
        text.SetResourceReference(FrameworkElement.StyleProperty, "TextArea");
        System.Windows.Automation.AutomationProperties.SetName(text, "Approved designations");
        var hint = new TextBlock { Margin = new Thickness(0, 4, 0, 0) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "Hint");
        frame.Body.Children.Add(Build.Text("Approved designations", size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6)));
        frame.Body.Children.Add(text);
        frame.Body.Children.Add(hint);

        frame.AddButton("Cancel", click: frame.Close);
        frame.AddButton("Replace list", ButtonVariant.Primary, click: () =>
        {
            AccountService.ReplacePlan plan = Session.Accounts.PlanReplaceDesignations(text.Text);
            if (plan.Result.Count == 0)
            {
                hint.Tag = "err";
                hint.Text = "Add at least one designation.";
                Field.SetIsInvalid(text, true);
                return;
            }
            Session.Accounts.ApplyReplaceDesignations(plan);
            frame.Close();
            onSaved();
            App.Host.ReapplyAccess();
            int added = plan.Result.Count - plan.Kept.Count;
            Ui.Toast(NoticeKind.Ok, "Designations replaced",
                plan.Kept.Count > 0
                    ? $"{string.Join(", ", plan.Kept.Select(k => k.Name))} kept because people still use {(plan.Kept.Count == 1 ? "it" : "them")}."
                    : $"{added} approved designations.",
                ms: 6000);
        });
        frame.Show(label: "Replace designations");
    }
}
