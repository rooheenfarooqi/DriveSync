using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DriveSync.App.Shell;
using DriveSync.Core.Accounts;

namespace DriveSync.App.Controls;

/// <summary>
/// The round initials badge (.avatar). The colour comes from the email, so the same person always has
/// the same one, exactly as in the prototype.
/// </summary>
public sealed class Avatar : FrameworkElement
{
    /// <summary>The eight hues of the prototype, in its order.</summary>
    private static readonly Color[] Hues =
    {
        Color.FromRgb(0x3F, 0xD0, 0xC0), Color.FromRgb(0x7F, 0xD6, 0xFF), Color.FromRgb(0x8F, 0x9B, 0xFF), Color.FromRgb(0xF0, 0xB4, 0x53),
        Color.FromRgb(0xFF, 0x8F, 0xAB), Color.FromRgb(0xB8, 0xE9, 0x86), Color.FromRgb(0xF5, 0xA3, 0x5C), Color.FromRgb(0xB9, 0x9B, 0xFF),
    };

    public static readonly DependencyProperty InitialsProperty = DependencyProperty.Register(nameof(Initials), typeof(string), typeof(Avatar),
        new FrameworkPropertyMetadata("?", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty EmailProperty = DependencyProperty.Register(nameof(Email), typeof(string), typeof(Avatar),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DiameterProperty = DependencyProperty.Register(nameof(Diameter), typeof(double), typeof(Avatar),
        new FrameworkPropertyMetadata(28.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Initials { get => (string)GetValue(InitialsProperty); set => SetValue(InitialsProperty, value); }
    public string Email { get => (string)GetValue(EmailProperty); set => SetValue(EmailProperty, value); }
    public double Diameter { get => (double)GetValue(DiameterProperty); set => SetValue(DiameterProperty, value); }

    public Avatar()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    /// <summary>The prototype's hue: the sum of the email's character codes, modulo eight.</summary>
    public static Color HueOf(string email)
    {
        int sum = 0;
        foreach (char c in email) sum += c;
        return Hues[((sum % Hues.Length) + Hues.Length) % Hues.Length];
    }

    public static Avatar For(UserRecord user, double diameter = 28) =>
        new() { Initials = user.Initials, Email = user.Email, Diameter = diameter, VerticalAlignment = VerticalAlignment.Center };

    protected override Size MeasureOverride(Size availableSize) => new(Diameter, Diameter);

    protected override void OnRender(DrawingContext dc)
    {
        double d = Diameter, r = d / 2;
        Color hue = HueOf(Email);
        // background: 32% of the hue over a dark ground; border: 45% of the hue.
        var fill = new SolidColorBrush(Mix(hue, Color.FromArgb(0x4D, 0, 0, 0), 0.32));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x73, hue.R, hue.G, hue.B)), 1);
        dc.DrawEllipse(fill, pen, new Point(r, r), r - 0.5, r - 0.5);

        double fontSize = d >= 44 ? 15 : d <= 24 ? 10 : 11;
        var text = new FormattedText(Initials, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(ThemeManager.Font("FontBody"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            fontSize, ThemeManager.Res("TextBrush"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(r - text.Width / 2, r - text.Height / 2));
    }

    private static Color Mix(Color top, Color under, double amount)
    {
        byte Part(byte a, byte b) => (byte)Math.Round(a * amount + b * (1 - amount));
        return Color.FromRgb(Part(top.R, under.R), Part(top.G, under.G), Part(top.B, under.B));
    }
}

/// <summary>The "Management" heading in the navigation rail; a divider line when the rail is collapsed.</summary>
public class NavGroup : ContentControl
{
    static NavGroup() => DefaultStyleKeyProperty.OverrideMetadata(typeof(NavGroup), new FrameworkPropertyMetadata(typeof(NavGroup)));

    public static readonly DependencyProperty CollapsedProperty = DependencyProperty.Register(nameof(Collapsed), typeof(bool), typeof(NavGroup),
        new PropertyMetadata(false));

    public bool Collapsed { get => (bool)GetValue(CollapsedProperty); set => SetValue(CollapsedProperty, value); }

    public NavGroup() => SetResourceReference(StyleProperty, "NavGroupHeading");
}

/// <summary>The sign-up form's four-segment password strength meter (.strength).</summary>
public sealed class StrengthMeter : FrameworkElement
{
    public static readonly DependencyProperty ScoreProperty = DependencyProperty.Register(nameof(Score), typeof(int), typeof(StrengthMeter),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Score { get => (int)GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }

    public StrengthMeter() => IsHitTestVisible = false;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 240 : availableSize.Width, 4);

    protected override void OnRender(DrawingContext dc)
    {
        const double gap = 4;
        double w = (ActualWidth - gap * 3) / 4;
        if (w <= 0) return;
        // 0 none, 1 red, 2–3 amber, 4 green — the prototype's colour ladder.
        Brush on = Score <= 1 ? ThemeManager.Res("ErrBrush") : Score < 4 ? ThemeManager.Res("WarnBrush") : ThemeManager.Res("OkBrush");
        Brush off = ThemeManager.Res("Layer3Brush");
        for (int i = 0; i < 4; i++)
            dc.DrawRoundedRectangle(i < Score ? on : off, null, new Rect(i * (w + gap), 0, w, 4), 2, 2);
    }
}

/// <summary>The three step dots at the top of the file-access flow (.steps-dots).</summary>
public sealed class StepDots : FrameworkElement
{
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(int), typeof(StepDots),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0, 1 or 2 — every dot up to and including this one is lit.</summary>
    public int Step { get => (int)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    public StepDots()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override Size MeasureOverride(Size availableSize) => new(18 * 3 + 6 * 2, 4);

    protected override void OnRender(DrawingContext dc)
    {
        Brush on = ThemeManager.Res("AccentBrush");
        Brush off = ThemeManager.Res("Layer3Brush");
        for (int i = 0; i < 3; i++)
            dc.DrawRoundedRectangle(i <= Step ? on : off, null, new Rect(i * 24, 0, 18, 4), 2, 2);
    }
}

/// <summary>
/// A password field with the design's show/hide eye button. A PasswordBox never puts the password in a
/// string, so showing it swaps in a TextBox and the two are kept in step.
/// </summary>
public sealed class PasswordField : Grid
{
    private readonly PasswordBox _hidden = new();
    private readonly TextBox _shown = new();
    private readonly UiButton _eye;
    private bool _syncing;

    public PasswordField(string automationName)
    {
        _hidden.SetResourceReference(FrameworkElement.StyleProperty, "PasswordInput");
        _shown.SetResourceReference(FrameworkElement.StyleProperty, "Input");
        _shown.Padding = new Thickness(12, 0, 40, 0);
        _shown.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(_hidden, automationName);
        System.Windows.Automation.AutomationProperties.SetName(_shown, automationName);

        _eye = new UiButton
        {
            Variant = ButtonVariant.Ghost, Small = true, IconOnly = true, Icon = "i-eye",
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3, 0), Width = 28, Height = 28, ToolTip = "Show",
        };
        System.Windows.Automation.AutomationProperties.SetName(_eye, "Show password");
        _eye.Click += (_, _) => Reveal(!IsRevealed);

        _hidden.PasswordChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            _shown.Text = _hidden.Password;
            _syncing = false;
            Changed?.Invoke();
        };
        _shown.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            _hidden.Password = _shown.Text;
            _syncing = false;
            Changed?.Invoke();
        };
        _hidden.KeyDown += OnKey;
        _shown.KeyDown += OnKey;

        Children.Add(_hidden);
        Children.Add(_shown);
        Children.Add(_eye);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Submitted?.Invoke();
    }

    public event Action? Changed;

    /// <summary>Enter in the field submits the form, as in the prototype.</summary>
    public event Action? Submitted;

    public string Password
    {
        get => IsRevealed ? _shown.Text : _hidden.Password;
        set
        {
            _syncing = true;
            _hidden.Password = value;
            _shown.Text = value;
            _syncing = false;
        }
    }

    public bool IsRevealed => _shown.Visibility == Visibility.Visible;

    public bool IsInvalid
    {
        set
        {
            Field.SetIsInvalid(_hidden, value);
            Field.SetIsInvalid(_shown, value);
        }
    }

    private void Reveal(bool show)
    {
        _shown.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _hidden.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        _eye.Icon = show ? "i-eye-off" : "i-eye";
        _eye.ToolTip = show ? "Hide" : "Show";
        System.Windows.Automation.AutomationProperties.SetName(_eye, show ? "Hide password" : "Show password");
        if (show) { _shown.Focus(); _shown.CaretIndex = _shown.Text.Length; }
        else _hidden.Focus();
    }

    public new void Focus() => (IsRevealed ? (Control)_shown : _hidden).Focus();

    /// <summary>Screenshot tour only.</summary>
    internal void SetPasswordForTour(string value) => Password = value;
}
