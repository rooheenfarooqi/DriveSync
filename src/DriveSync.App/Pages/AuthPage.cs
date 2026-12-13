using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DriveSync.App.Controls;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Pages;

/// <summary>
/// Sign in and Create an account (design pages 5–9): the brand panel on the left with the blinking
/// mock search box and three feature rows, the form on the right. Every message is the prototype's.
/// </summary>
public sealed class AuthPage : UserControl
{
    private readonly Grid _layout = new();
    private readonly Border _brand = new();
    private readonly ScrollViewer _formHost = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
        Padding = new Thickness(28, 44, 28, 44),
    };

    private bool _signUp;

    public AuthPage()
    {
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _layout.RowDefinitions.Add(new RowDefinition());
        BuildBrandPanel();
        _layout.Children.Add(_brand);
        Grid.SetColumn(_formHost, 1);
        _layout.Children.Add(_formHost);

        var root = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = _layout };
        root.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        root.SetResourceReference(Border.BackgroundProperty, "ContentBrush");
        Content = root;
    }

    /// <summary>"Sign in" or "Create account" — the title-bar breadcrumb.</summary>
    public string Crumb => _signUp ? "Create account" : "Sign in";

    public event Action? CrumbChanged;

    public void ShowSignIn() => Show(signUp: false);
    public void ShowSignUp() => Show(signUp: true);

    /// <summary>Screenshot tour only: picks an account type and submits, to capture the two states.</summary>
    internal void PickRoleForTour(UserRole role)
    {
        if (_formHost.Content is not DependencyObject form) return;
        foreach (RadioButton card in FindAll<RadioButton>(form).Where(r => r.GroupName == "account-type"))
            if (Equals(System.Windows.Automation.AutomationProperties.GetName(card).StartsWith("Admin"), role == UserRole.Admin))
                card.IsChecked = true;
    }

    /// <summary>Screenshot tour only: types a pair that does not match an account and signs in.</summary>
    internal void FillSignInForTour(string email, string password)
    {
        if (_formHost.Content is not DependencyObject form) return;
        TextBox? box = FindAll<TextBox>(form).FirstOrDefault();
        if (box != null) box.Text = email;
        FindAll<PasswordField>(form).FirstOrDefault()?.SetPasswordForTour(password);
        SubmitForTour();
    }

    /// <summary>Screenshot tour only: presses Create account so the validation messages appear.</summary>
    internal void SubmitForTour()
    {
        if (_formHost.Content is not DependencyObject form) return;
        UiButton? submit = FindAll<UiButton>(form).FirstOrDefault(b => Equals(b.Content, "Create account") || Equals(b.Content, "Sign in"));
        submit?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (T child in FindAll<T>(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }

    private void Show(bool signUp)
    {
        _signUp = signUp;
        _formHost.Content = signUp ? BuildSignUp() : BuildSignIn();
        _formHost.ScrollToTop();
        Motion.Enter((FrameworkElement)_formHost.Content);
        CrumbChanged?.Invoke();
        Dispatcher.BeginInvoke(() => FocusFirstField((DependencyObject)_formHost.Content), System.Windows.Threading.DispatcherPriority.Input);
    }

    private static void FocusFirstField(DependencyObject root)
    {
        if (root is TextBox { IsVisible: true, IsEnabled: true } box) { box.Focus(); return; }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            FocusFirstField(VisualTreeHelper.GetChild(root, i));
    }

    public void OnBand(LayoutBand band)
    {
        bool narrow = band is LayoutBand.Narrow or LayoutBand.Tiny;
        // Under 920 px the brand panel stacks above the form and loses its features and mock search.
        _layout.ColumnDefinitions[0].Width = narrow ? new GridLength(0) : new GridLength(1.05, GridUnitType.Star);
        _brand.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        _formHost.Padding = band == LayoutBand.Tiny ? new Thickness(16, 24, 16, 24) : new Thickness(28, 44, 28, 44);
        if (_formHost.Content is FrameworkElement form) form.MaxWidth = 440;
    }

    // ==================================================================
    // The brand panel
    // ==================================================================

    private void BuildBrandPanel()
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(56, 48, 56, 48) };

        var mark = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 24) };
        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Logo.png")),
            Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        mark.Children.Add(logo);
        TextBlock name = Build.Text("DriveSync", size: 18, weight: FontWeights.SemiBold);
        name.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        mark.Children.Add(name);
        stack.Children.Add(mark);

        var headline = new TextBlock
        {
            Text = "Find any file on this PC in a blink",
            FontSize = 40, FontWeight = FontWeights.SemiBold, LineHeight = 44,
            TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 0, 0, 24),
        };
        headline.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        headline.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        stack.Children.Add(headline);

        var blurb = new TextBlock
        {
            Text = "Type part of a name and the file is there, with a short summary so you know it's the right one before you open it.",
            FontSize = 15, LineHeight = 24, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(0, 0, 0, 24),
        };
        blurb.SetResourceReference(TextBlock.ForegroundProperty, "Text2Brush");
        stack.Children.Add(blurb);

        stack.Children.Add(MockSearch());

        var features = new StackPanel { Margin = new Thickness(0, 24, 0, 0) };
        (string Icon, string Title, string Sub)[] rows =
        {
            ("i-bolt", "Instant results", "Answers as you type"),
            ("i-sparkle", "Summaries before you open", "Key sentences from the file itself"),
            ("i-shield", "Private by design", "Your files never leave this device"),
        };
        foreach (var (icon, title, sub) in rows)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(Build.AccentGlyph(icon));
            var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Build.Text(title, weight: FontWeights.SemiBold));
            text.Children.Add(Build.Text(sub, size: 12.5, brush: "Text3Brush"));
            row.Children.Add(text);
            features.Children.Add(row);
        }
        stack.Children.Add(features);

        _brand.Child = stack;
        _brand.BorderThickness = new Thickness(0, 0, 1, 0);
        _brand.ClipToBounds = true;
        _brand.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        // The design's two soft radial washes behind the panel.
        var wash = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.18, 0.22), Center = new Point(0.18, 0.22), RadiusX = 0.62, RadiusY = 0.7,
        };
        Color accent = (Color)Application.Current.Resources["AccentColor"];
        wash.GradientStops.Add(new GradientStop(Color.FromArgb(0x2B, accent.R, accent.G, accent.B), 0));
        wash.GradientStops.Add(new GradientStop(Colors.Transparent, 0.7));
        _brand.Background = wash;
    }

    private static Border MockSearch()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glass = new Icon { Kind = "i-search", Size = 18, VerticalAlignment = VerticalAlignment.Center };
        glass.SetResourceReference(Icon.ForegroundProperty, "Text2Brush");
        row.Children.Add(glass);
        TextBlock query = Build.Text("budget 2026", brush: "Text2Brush", margin: new Thickness(10, 0, 0, 0));
        Grid.SetColumn(query, 1);
        row.Children.Add(query);

        var caret = new Border { Width = 1.5, Height = 18, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        caret.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        Grid.SetColumn(caret, 2);
        row.Children.Add(caret);
        if (Motion.Enabled)
        {
            // blink 1.1s steps(1) infinite
            var blink = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(1.1), RepeatBehavior = RepeatBehavior.Forever };
            blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromPercent(0)));
            blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0.5)));
            caret.BeginAnimation(OpacityProperty, blink);
        }

        var box = new Border
        {
            Height = 46, Padding = new Thickness(16, 0, 16, 0),
            BorderThickness = new Thickness(1), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, Child = row,
        };
        PillShape.SetIsPill(box, true);
        box.SetResourceReference(Border.BackgroundProperty, "SearchBoxBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "Stroke2Brush");
        box.SetResourceReference(UIElement.EffectProperty, "Shadow2");
        return box;
    }

    // ==================================================================
    // Sign in
    // ==================================================================

    private FrameworkElement BuildSignIn()
    {
        var card = new StackPanel { MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Center };

        var title = Build.Text("Sign in", size: 26, weight: FontWeights.SemiBold);
        title.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        card.Children.Add(title);
        card.Children.Add(Build.Text("Welcome back. Sign in to search your files.", style: "Muted", margin: new Thickness(0, 4, 0, 16)));

        var errorHost = new ContentControl { Focusable = false, Margin = new Thickness(0, 0, 0, 0) };
        card.Children.Add(errorHost);

        var email = new TextBox();
        email.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        Field.SetPlaceholder(email, "name@company.com");
        System.Windows.Automation.AutomationProperties.SetName(email, "Email");
        TextBlock emailHint = Hint();
        card.Children.Add(FieldBlock("Email", email, emailHint));

        var password = new PasswordField("Password");
        TextBlock passwordHint = Hint();
        card.Children.Add(FieldBlock("Password", password, passwordHint));

        var remember = new CheckBox { Content = "Keep me signed in", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        remember.SetResourceReference(FrameworkElement.StyleProperty, "Check");
        var forgot = Link("Forgot password?");
        var forgotHost = new ContentControl { Focusable = false };
        forgot.Click += (_, _) => forgotHost.Content = Build.Infobar("info", "i-info",
            Build.Text(AccountRules.ForgotPassword, brush: "TextBrush"));

        var optionRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        optionRow.ColumnDefinitions.Add(new ColumnDefinition());
        optionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        optionRow.Children.Add(remember);
        Grid.SetColumn(forgot, 1);
        optionRow.Children.Add(forgot);
        card.Children.Add(optionRow);
        forgotHost.Margin = new Thickness(0, 12, 0, 0);
        card.Children.Add(forgotHost);

        UiButton submit = Build.Button("Sign in", variant: ButtonVariant.Primary);
        submit.Height = 38;
        submit.Margin = new Thickness(0, 16, 0, 0);
        submit.HorizontalContentAlignment = HorizontalAlignment.Center;
        card.Children.Add(submit);

        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        footer.Children.Add(Build.Text("New to DriveSync? ", brush: "Text2Brush"));
        Button create = Link("Create an account");
        create.Click += (_, _) => ShowSignUp();
        footer.Children.Add(create);
        card.Children.Add(footer);

        void Submit()
        {
            string address = email.Text.Trim();
            string secret = password.Password;
            string? emailError = AccountRules.SignInEmail(address);
            string? passwordError = AccountRules.SignInPassword(secret);
            SetHint(email, emailHint, emailError);
            password.IsInvalid = passwordError != null;
            SetHint(passwordHint, passwordError);
            if (emailError != null) { email.Focus(); return; }
            if (passwordError != null) { password.Focus(); return; }

            SignInResult result = Session.Accounts.SignIn(address, secret, remember.IsChecked == true);
            switch (result.Outcome)
            {
                case SignInOutcome.NoMatch:
                    errorHost.Content = Error(AccountRules.SignInNoMatch);
                    password.Focus();
                    return;
                case SignInOutcome.Disabled:
                    errorHost.Content = Error(AccountRules.SignInDisabled);
                    return;
                default:
                    errorHost.Content = null;
                    App.Host.AfterSignIn(result.User!, justCreated: false);
                    return;
            }
        }

        submit.Click += (_, _) => Submit();
        password.Submitted += Submit;
        email.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };

        AddExampleAccounts(card, email, password, Submit);
        return card;
    }

    /// <summary>
    /// The prototype's "try an example account" chips. DEBUG builds only, and only when the example
    /// accounts were actually seeded, so a release never shows a password.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void AddExampleAccounts(StackPanel card, TextBox email, PasswordField password, Action submit)
    {
        if (Environment.GetEnvironmentVariable("DRIVESYNC_DEMO_ACCOUNTS") != "1") return;
        var box = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        box.Children.Add(Build.Text("Prototype · try an example account:", size: 12, brush: "Text3Brush", margin: new Thickness(0, 0, 6, 6)));
        foreach (var (label, address) in new[]
                 {
                     ("Admin", "sara.khan@example.org"),
                     ("Manager", "bilal.ahmed@example.org"),
                     ("User", "hina.tariq@example.org"),
                 })
        {
            string pick = address;
            box.Children.Add(Build.Chip(label, null, () =>
            {
                email.Text = pick;
                password.Password = "demo1234";
            }));
        }
        var note = new WrapPanel { Width = double.NaN };
        note.Children.Add(Build.Text("Password for all three: ", size: 12, brush: "Text3Brush"));
        note.Children.Add(Build.Mono("demo1234", 12, "Text2Brush", trim: false));
        box.Children.Add(note);

        var rule = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 0) };
        rule.SetResourceReference(Border.BackgroundProperty, "Stroke2Brush");
        card.Children.Add(rule);
        card.Children.Add(box);
    }

    // ==================================================================
    // Sign up
    // ==================================================================

    private UserRole _role = UserRole.User;
    private int? _designationId;

    private FrameworkElement BuildSignUp()
    {
        _role = UserRole.User;
        _designationId = null;

        var card = new StackPanel { MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Center };
        var title = Build.Text("Create your account", size: 26, weight: FontWeights.SemiBold);
        title.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        card.Children.Add(title);
        card.Children.Add(Build.Text("It takes a minute. You'll choose which folders DriveSync can read next.",
            style: "Muted", margin: new Thickness(0, 4, 0, 16)));

        var name = new TextBox();
        name.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        Field.SetPlaceholder(name, "Your name");
        System.Windows.Automation.AutomationProperties.SetName(name, "Full name");
        TextBlock nameHint = Hint();
        card.Children.Add(FieldBlock("Full name", name, nameHint));

        var email = new TextBox();
        email.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        Field.SetPlaceholder(email, "name@company.com");
        System.Windows.Automation.AutomationProperties.SetName(email, "Work email");
        TextBlock emailHint = Hint();
        card.Children.Add(FieldBlock("Work email", email, emailHint));

        var password = new PasswordField("Password");
        TextBlock passwordHint = Hint();
        var confirm = new PasswordField("Confirm password");
        TextBlock confirmHint = Hint();

        var pair = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        FrameworkElement left = FieldBlock("Password", password, passwordHint);
        FrameworkElement right = FieldBlock("Confirm password", confirm, confirmHint);
        left.Margin = new Thickness(0, 0, 6, 12);
        right.Margin = new Thickness(6, 0, 0, 12);
        pair.Children.Add(left);
        Grid.SetColumn(right, 1);
        pair.Children.Add(right);
        card.Children.Add(pair);

        var strength = new StrengthMeter { Margin = new Thickness(0, 0, 0, 16) };
        card.Children.Add(strength);
        password.Changed += () =>
        {
            strength.Score = AccountRules.Strength(password.Password);
            passwordHint.Tag = null;
            passwordHint.Text = AccountRules.StrengthHint(password.Password);
        };

        card.Children.Add(Build.Text("Account type", size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6)));
        var cards = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        var extraHost = new ContentControl { Focusable = false };

        RadioButton adminCard = RoleCard("i-key", "Admin", "Manage folders, people, designations and settings.");
        RadioButton userCard = RoleCard("i-user", "User", "Search files and read summaries. Nothing else to set up.");
        adminCard.Margin = new Thickness(0, 0, 5, 0);
        userCard.Margin = new Thickness(5, 0, 0, 0);
        userCard.IsChecked = true;
        cards.Children.Add(adminCard);
        Grid.SetColumn(userCard, 1);
        cards.Children.Add(userCard);
        System.Windows.Automation.AutomationProperties.SetName(cards, "Account type");
        card.Children.Add(cards);
        card.Children.Add(extraHost);

        TextBlock? designationHint = null;
        Border? designationWrap = null;
        TextBox? code = null;
        TextBlock? codeHint = null;

        void DrawExtra()
        {
            designationHint = null;
            designationWrap = null;
            code = null;
            codeHint = null;
            if (_role == UserRole.User)
            {
                var drop = new DropDown { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var options = new List<DropOption> { new(0, "Choose your designation") };
                foreach (DesignationRecord d in Session.Accounts.Designations) options.Add(new DropOption(d.Id, d.Name));
                drop.SetOptions(options, _designationId ?? 0);
                System.Windows.Automation.AutomationProperties.SetName(drop, "Designation");
                designationHint = Hint();
                designationHint.Text = AccountRules.DesignationHint;
                var wrap = new Border { Child = drop };
                designationWrap = wrap;
                drop.Changed += v =>
                {
                    _designationId = (int)v == 0 ? null : (int)v;
                    Field.SetIsInvalid(drop, false);
                    designationHint!.Tag = null;
                    designationHint.Text = AccountRules.DesignationHint;
                };
                extraHost.Content = FieldBlock("Designation", wrap, designationHint);
            }
            else if (Session.Accounts.Signup.RequireAdminCode && !Session.Accounts.NeedsFirstAdmin)
            {
                code = new TextBox();
                code.SetResourceReference(FrameworkElement.StyleProperty, "InputMono");
                Field.SetPlaceholder(code, "Given to you by your organisation");
                System.Windows.Automation.AutomationProperties.SetName(code, "Admin code");
                codeHint = Hint();
                codeHint.Text = "Admin accounts need a code from an existing admin.";
                extraHost.Content = FieldBlock("Admin code", code, codeHint);
            }
            else if (Session.Accounts.NeedsFirstAdmin)
            {
                extraHost.Content = Build.Infobar("info", "i-info", Build.Text(
                    "No admin account exists yet, so this first one doesn't need a code. DriveSync will ask for one after that.",
                    brush: "TextBrush"));
            }
            else
            {
                extraHost.Content = Build.Infobar("info", "i-info", Build.Text(
                    "Admins can see indexing details, manage people and change every setting.", brush: "TextBrush"));
            }
            if (extraHost.Content is FrameworkElement fe) Motion.Enter(fe);
        }

        void Pick(UserRole role)
        {
            _role = role;
            (role == UserRole.Admin ? adminCard : userCard).IsChecked = true;
            DrawExtra();
        }

        adminCard.Checked += (_, _) => { if (_role != UserRole.Admin) Pick(UserRole.Admin); };
        userCard.Checked += (_, _) => { if (_role != UserRole.User) Pick(UserRole.User); };
        // Arrow keys move between the two cards, as in the prototype.
        void Arrows(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
            e.Handled = true;
            UserRole next = _role == UserRole.Admin ? UserRole.User : UserRole.Admin;
            Pick(next);
            (next == UserRole.Admin ? adminCard : userCard).Focus();
        }
        adminCard.KeyDown += Arrows;
        userCard.KeyDown += Arrows;
        DrawExtra();

        UiButton submit = Build.Button("Create account", variant: ButtonVariant.Primary);
        submit.Height = 38;
        submit.Margin = new Thickness(0, 16, 0, 0);
        submit.HorizontalContentAlignment = HorizontalAlignment.Center;
        card.Children.Add(submit);

        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        footer.Children.Add(Build.Text("Already have an account? ", brush: "Text2Brush"));
        Button signIn = Link("Sign in");
        signIn.Click += (_, _) => ShowSignIn();
        footer.Children.Add(signIn);
        card.Children.Add(footer);

        void Submit()
        {
            string fullName = name.Text.Trim();
            string address = email.Text.Trim();
            string p1 = password.Password, p2 = confirm.Password;

            string? nameError = AccountRules.FullName(fullName);
            string? emailError = AccountRules.SignUpEmail(address, Session.Accounts.EmailInUse(address));
            string? passwordError = AccountRules.Password(p1);
            string? confirmError = AccountRules.ConfirmPassword(p1, p2);
            string? designationError = _role == UserRole.User && _designationId == null ? AccountRules.DesignationRequired : null;
            string? codeError = null;
            if (_role == UserRole.Admin && code != null &&
                !AccountRules.AdminCodeMatches(code.Text, Session.Accounts.Signup.AdminCode))
                codeError = AccountRules.AdminCodeWrong;

            SetHint(name, nameHint, nameError);
            SetHint(email, emailHint, emailError);
            password.IsInvalid = passwordError != null;
            // The password hint doubles as the strength meter's text, so it only turns red for a real error.
            if (passwordError != null) SetHint(passwordHint, passwordError);
            else { passwordHint.Tag = null; passwordHint.Text = AccountRules.StrengthHint(p1); }
            confirm.IsInvalid = confirmError != null;
            SetHint(confirmHint, confirmError);
            if (designationWrap != null && designationHint != null)
            {
                Field.SetIsInvalid((DependencyObject)designationWrap.Child, designationError != null);
                designationHint.Tag = designationError != null ? "err" : null;
                designationHint.Text = designationError ?? AccountRules.DesignationHint;
            }
            if (code != null && codeHint != null)
            {
                Field.SetIsInvalid(code, codeError != null);
                codeHint.Tag = codeError != null ? "err" : null;
                codeHint.Text = codeError ?? "Admin accounts need a code from an existing admin.";
            }

            if (nameError != null) { name.Focus(); return; }
            if (emailError != null) { email.Focus(); return; }
            if (passwordError != null) { password.Focus(); return; }
            if (confirmError != null) { confirm.Focus(); return; }
            if (designationError != null) { designationWrap?.Child.Focus(); return; }
            if (codeError != null) { code?.Focus(); return; }

            UserRecord created = Session.Accounts.SignUp(fullName, address, p1, _role, _designationId);
            App.Host.AfterSignIn(created, justCreated: true);
        }

        submit.Click += (_, _) => Submit();
        confirm.Submitted += Submit;
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        email.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        return card;
    }

    private static RadioButton RoleCard(string icon, string label, string description)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new Icon { Kind = icon, Size = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(Build.Text(label, weight: FontWeights.SemiBold));

        var ring = new Grid { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var outer = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5) };
        outer.SetResourceReference(Border.BorderBrushProperty, "Text2Brush");
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        dot.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        ring.Children.Add(outer);
        ring.Children.Add(dot);

        var headRow = new Grid();
        headRow.ColumnDefinitions.Add(new ColumnDefinition());
        headRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headRow.Children.Add(head);
        Grid.SetColumn(ring, 1);
        headRow.Children.Add(ring);

        var body = new StackPanel();
        body.Children.Add(headRow);
        TextBlock sub = Build.Text(description, size: 12, brush: "Text2Brush");
        sub.TextWrapping = TextWrapping.Wrap;
        sub.LineHeight = 17;
        sub.VerticalAlignment = VerticalAlignment.Top;
        sub.Margin = new Thickness(0, 0, 0, 2);
        body.Children.Add(sub);

        var card = new RadioButton { Content = body, GroupName = "account-type" };
        card.SetResourceReference(FrameworkElement.StyleProperty, "RoleCard");
        System.Windows.Automation.AutomationProperties.SetName(card, label + ". " + description);
        card.Checked += (_, _) =>
        {
            outer.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            dot.Opacity = 1;
        };
        card.Unchecked += (_, _) =>
        {
            outer.SetResourceReference(Border.BorderBrushProperty, "Text2Brush");
            dot.Opacity = 0;
        };
        return card;
    }

    // ==================================================================
    // Small builders shared by both forms
    // ==================================================================

    private static TextBlock Hint()
    {
        var hint = new TextBlock { Margin = new Thickness(0, 4, 0, 0) };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "Hint");
        return hint;
    }

    private static void SetHint(TextBlock hint, string? message)
    {
        hint.Tag = message != null ? "err" : null;
        hint.Text = message ?? "";
    }

    private static void SetHint(DependencyObject field, TextBlock hint, string? message)
    {
        Field.SetIsInvalid(field, message != null);
        SetHint(hint, message);
    }

    private static FrameworkElement FieldBlock(string label, UIElement input, TextBlock hint)
    {
        var block = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        TextBlock caption = Build.Text(label, size: 12.5, brush: "Text2Brush", margin: new Thickness(0, 0, 0, 6));
        caption.HorizontalAlignment = HorizontalAlignment.Left;
        block.Children.Add(caption);
        block.Children.Add(input);
        block.Children.Add(hint);
        return block;
    }

    private static Button Link(string text)
    {
        var b = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(FrameworkElement.StyleProperty, "LinkButton");
        return b;
    }

    private static UIElement Error(string message) =>
        new Border
        {
            Margin = new Thickness(0, 0, 0, 12),
            Child = Build.Infobar("err", "i-error", Build.Text(message, brush: "ErrTextBrush")),
        };
}
