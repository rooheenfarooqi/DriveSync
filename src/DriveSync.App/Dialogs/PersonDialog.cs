using System.Windows;
using System.Windows.Controls;
using DriveSync.App.Controls;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Dialogs;

/// <summary>
/// Add a person and Edit person (design page 26). A new account gets an auto-generated temporary
/// password with Copy; an existing one gets Reset password, whose new password is only saved when
/// the admin chooses Save changes.
/// </summary>
public static class PersonDialog
{
    public static void Add(Action onSaved) => Show(null, onSaved);

    public static void Edit(UserRecord user, Action onSaved) => Show(user, onSaved);

    private static void Show(UserRecord? existing, Action onSaved)
    {
        bool isNew = existing == null;
        var surface = new Border();
        DialogHandle handle = Ui.Dialog(surface, label: isNew ? "Add a person" : "Edit person");

        // The draft the dialog edits; the real account is only touched on Save.
        string name = existing?.FullName ?? "";
        string email = existing?.Email ?? "";
        UserRole role = existing?.Role ?? UserRole.User;
        int? designationId = existing?.DesignationId ?? Session.Accounts.Designations.FirstOrDefault()?.Id;
        string? newPassword = isNew ? PasswordHasher.TemporaryPassword() : null;

        void Draw()
        {
            var frame = new DialogFrame(null, null) { Handle = handle };

            frame.Body.Children.Add(Build.Text(isNew ? "Add a person" : "Edit " + existing!.FullName, style: "DialogTitle"));
            TextBlock description = Build.Text(isNew
                ? "They'll sign in with the temporary password below and be asked to share their folders the first time."
                : "Changes apply the next time they open DriveSync.", style: "Muted");
            description.TextWrapping = TextWrapping.Wrap;
            description.Margin = new Thickness(0, 0, 0, 16);
            frame.Body.Children.Add(description);

            var nameBox = new TextBox { Text = name };
            nameBox.SetResourceReference(FrameworkElement.StyleProperty, "Input");
            System.Windows.Automation.AutomationProperties.SetName(nameBox, "Full name");
            TextBlock nameHint = Hint();
            frame.Body.Children.Add(FieldBlock("Full name", nameBox, nameHint));

            var emailBox = new TextBox { Text = email };
            emailBox.SetResourceReference(FrameworkElement.StyleProperty, "Input");
            System.Windows.Automation.AutomationProperties.SetName(emailBox, "Email");
            TextBlock emailHint = Hint();
            frame.Body.Children.Add(FieldBlock("Email", emailBox, emailHint));

            // Account type: Admin / User, with the last-admin rule explained inline.
            TextBlock roleHint = Hint();
            var segments = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (value, label) in new[] { (UserRole.Admin, "Admin"), (UserRole.User, "User") })
            {
                UserRole pick = value;
                var b = new RadioButton { Content = label, GroupName = "person-role", IsChecked = role == value };
                b.SetResourceReference(FrameworkElement.StyleProperty, "SegButton");
                b.Checked += (_, _) =>
                {
                    if (role == pick) return;
                    name = nameBox.Text;
                    email = emailBox.Text;
                    if (!isNew && existing!.Role == UserRole.Admin && pick == UserRole.User && Session.Accounts.IsLastActiveAdmin(existing))
                    {
                        roleHint.Tag = "err";
                        roleHint.Text = "DriveSync needs at least one admin. Make someone else an admin first.";
                        b.IsChecked = false;
                        return;
                    }
                    role = pick;
                    if (role == UserRole.User && designationId == null)
                        designationId = Session.Accounts.Designations.FirstOrDefault()?.Id;
                    Draw();
                };
                segments.Children.Add(b);
            }
            var segBox = new Border { Child = segments };
            segBox.SetResourceReference(FrameworkElement.StyleProperty, "SegGroup");
            System.Windows.Automation.AutomationProperties.SetName(segBox, "Account type");
            frame.Body.Children.Add(FieldBlock("Account type", segBox, roleHint));

            if (role == UserRole.User)
            {
                var drop = new DropDown { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                // "· manager access" marks the designations that make someone a Manager.
                drop.SetOptions(Session.Accounts.Designations.Select(d =>
                    new DropOption(d.Id, d.Name + (d.AccessLevel == DesignationLevel.Manager ? " · manager access" : ""))), designationId);
                System.Windows.Automation.AutomationProperties.SetName(drop, "Designation");
                drop.Changed += v => designationId = (int)v;
                frame.Body.Children.Add(FieldBlock("Designation", drop, Hint()));
            }

            if (isNew)
            {
                frame.Body.Children.Add(FieldBlock("Temporary password", PasswordBox(newPassword!),
                    HintText("Share it with them privately. They can change it after signing in.")));
            }
            else
            {
                var resetHost = new ContentControl { Focusable = false };
                var resetRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                resetRow.ColumnDefinitions.Add(new ColumnDefinition());
                resetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel();
                text.Children.Add(Build.Text("Password", weight: FontWeights.Medium));
                text.Children.Add(HintText("Set a new temporary password if they forgot theirs."));
                resetRow.Children.Add(text);
                UiButton reset = Build.Button("Reset password", small: true, onClick: () =>
                {
                    newPassword = PasswordHasher.TemporaryPassword();
                    var shown = new StackPanel();
                    shown.Children.Add(PasswordBox(newPassword));
                    TextBlock saved = HintText("Saved when you choose Save changes.");
                    saved.Tag = "warn";
                    shown.Children.Add(saved);
                    resetHost.Content = shown;
                    Motion.Enter(shown);
                });
                reset.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(reset, 1);
                resetRow.Children.Add(reset);
                frame.Body.Children.Add(resetRow);
                frame.Body.Children.Add(resetHost);
            }

            frame.AddButton("Cancel", click: frame.Close);
            frame.AddButton(isNew ? "Add person" : "Save changes", ButtonVariant.Primary, click: () =>
            {
                name = nameBox.Text.Trim();
                email = emailBox.Text.Trim();
                string? nameError = AccountRules.PersonName(name);
                string? emailError = AccountRules.PersonEmail(email, Session.Accounts.EmailInUse(email, existing?.Id));
                Field.SetIsInvalid(nameBox, nameError != null);
                nameHint.Tag = nameError != null ? "err" : null;
                nameHint.Text = nameError ?? "";
                Field.SetIsInvalid(emailBox, emailError != null);
                emailHint.Tag = emailError != null ? "err" : null;
                emailHint.Text = emailError ?? "";
                if (nameError != null) { nameBox.Focus(); return; }
                if (emailError != null) { emailBox.Focus(); return; }

                try
                {
                    if (isNew)
                    {
                        Session.Accounts.AddPerson(name, email, role, role == UserRole.User ? designationId : null, newPassword!);
                        Ui.Toast(NoticeKind.Ok, $"{name} added", "Share the temporary password with them.");
                    }
                    else
                    {
                        Session.Accounts.UpdatePerson(existing!.Id, name, email, role, role == UserRole.User ? designationId : null, newPassword);
                        Ui.Toast(NoticeKind.Ok, "Changes saved", ms: 2400);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or PermissionDeniedException)
                {
                    roleHint.Tag = "err";
                    roleHint.Text = ex.Message;
                    return;
                }
                frame.Close();
                onSaved();
                // Editing your own account can change what you may see, so the window re-checks.
                App.Host.ReapplyAccess();
            });

            surface.Child = frame.Root;
            Motion.Enter(frame.Root);
        }

        Draw();
    }

    /// <summary>The dashed box holding a temporary password, with Copy.</summary>
    private static Border PasswordBox(string password)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock text = Build.Mono(password, 13, "TextBrush", trim: false);
        text.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(text);
        UiButton copy = Build.Button("Copy", "i-copy", small: true, onClick: () => Ui.Copy(password, "Password"));
        copy.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(copy, 1);
        row.Children.Add(copy);
        var box = new Border { Child = row };
        box.SetResourceReference(FrameworkElement.StyleProperty, "TempPassword");
        return box;
    }

    private static TextBlock Hint()
    {
        var hint = new TextBlock { Margin = new Thickness(0, 4, 0, 0) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "Hint");
        return hint;
    }

    private static TextBlock HintText(string text)
    {
        TextBlock hint = Hint();
        hint.Text = text;
        return hint;
    }

    private static FrameworkElement FieldBlock(string label, UIElement input, TextBlock hint)
    {
        var block = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        block.Children.Add(Build.Text(label, size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6)));
        block.Children.Add(input);
        block.Children.Add(hint);
        return block;
    }
}
