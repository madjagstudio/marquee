using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;
using WpfCanvas = System.Windows.Controls.Canvas;

namespace Marquee.Editor.Controls;

/// A colour picked in the picker, as layout.yaml writes it ("#RRGGBB", or "#RRGGBBAA" when it isn't opaque).
public sealed class ColorPickedEventArgs(string hex) : EventArgs
{
    public string Hex { get; } = hex;
}

/// The colour picker the properties panel and the gradient editor share, written for the editor (no packages): an HSV
/// square and a hue strip, an alpha strip with an opacity box, a hex box and the recent colours (RecentColors.Shared).
/// - Color is the colour shown, set from outside; the picker keeps its own hue, saturation and value (Hsva), so a
///   colour dragged to grey or black keeps its hue.
/// - ColorChanging is raised as the mouse drags in the square or a strip; ColorCommitted when it is let go, a hex or
///   opacity is typed (Enter, or leaving the box) or a recent colour is clicked. A run of ColorChanging is one undo
///   step, closed by the ColorCommitted after it. Numeric edits commit once without preview events.
public partial class ColorPicker : UserControl
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(nameof(Color), typeof(string),
        typeof(ColorPicker), new FrameworkPropertyMetadata("#FFFFFF", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnColorChanged));

    Hsva _hsva = new(0, 0, 1, 1);
    FrameworkElement? _dragging;
    bool _setting;
    bool _opacityDirty;
    bool _showingOpacity;
    bool _hexDirty;
    bool _showingHex;
    Button? _recentPressed;

    public ColorPicker()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            RecentColors.Shared.Changed += OnRecentChanged;
            ShowRecent();
            DiscardPendingEdits();
            Show();
        };
        Unloaded += (_, _) =>
        {
            RecentColors.Shared.Changed -= OnRecentChanged;
            DiscardPendingEdits();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) DiscardPendingEdits(); };
        DataContextChanged += (_, _) => DiscardPendingEdits();
        SizeChanged += (_, _) => Show();
        PreviewLostKeyboardFocus += (_, e) =>
        {
            // Keep the text box focused during a swatch press; only Click replaces its text.
            if (_recentPressed is not null && ReferenceEquals(e.NewFocus, _recentPressed)) e.Handled = true;
        };
    }

    /// The colour, as layout.yaml writes it.
    public string Color
    {
        get => (string)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// The hue, saturation, value and alpha the picker shows.
    public Hsva Current => _hsva;

    /// RGB shader uniforms cannot represent transparency.
    public bool ShowAlpha
    {
        get => AlphaControls.Visibility == Visibility.Visible;
        set
        {
            var visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (!value) ShowOpacity();
            AlphaControls.Visibility = visibility;
            AlphaStrip.Visibility = visibility;
        }
    }

    public event EventHandler<ColorPickedEventArgs>? ColorChanging;

    public event EventHandler<ColorPickedEventArgs>? ColorCommitted;

    static void OnColorChanged(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorPicker)owner;
        if (picker._setting || !ColorText.TryParse(e.NewValue as string, out var color)) return;
        var next = Hsva.FromColor(color);
        // A grey has no hue of its own, and black no saturation: keep the ones chosen.
        if (next.S == 0 || next.V == 0) next = next with { H = picker._hsva.H };
        if (next.V == 0) next = next with { S = picker._hsva.S };
        picker._hsva = next;
        picker.DiscardPendingEdits();
        picker.Show();
    }

    void OnAreaDown(object sender, MouseButtonEventArgs e)
    {
        // A drag replaces typed text even when the text box keeps keyboard focus.
        DiscardPendingEdits();
        var area = (FrameworkElement)sender;
        _dragging = area;
        area.CaptureMouse();
        Pick(area, e.GetPosition(area));
        e.Handled = true;
    }

    void OnAreaMove(object sender, MouseEventArgs e)
    {
        if (_dragging is { } area && ReferenceEquals(area, sender)) Pick(area, e.GetPosition(area));
    }

    void OnAreaUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging is not { } area || !ReferenceEquals(area, sender)) return;
        _dragging = null;
        area.ReleaseMouseCapture();
        Commit();
        e.Handled = true;
    }

    void OnAreaLost(object sender, MouseEventArgs e)
    {
        if (_dragging is not { } area || !ReferenceEquals(area, sender)) return;
        _dragging = null;
        Commit();
    }

    /// Moves the square's or a strip's thumb to `at`, and the colour with it.
    void Pick(FrameworkElement area, Point at)
    {
        var x = area.ActualWidth > 0 ? Math.Clamp(at.X / area.ActualWidth, 0, 1) : 0;
        var y = area.ActualHeight > 0 ? Math.Clamp(at.Y / area.ActualHeight, 0, 1) : 0;
        _hsva = area == Square ? _hsva with { S = x, V = 1 - y }
            : area == HueStrip ? _hsva with { H = x * 360 }
            : _hsva with { A = x };
        Changed(commit: false);
    }

    string OpacityText() => ColorText.OpacityPercent(_hsva.ToColor())
        .ToString(CultureInfo.InvariantCulture);

    void ShowOpacity()
    {
        _showingOpacity = true;
        try { OpacityBox.Text = OpacityText(); }
        finally { _showingOpacity = false; }
        _opacityDirty = false;
    }

    void ShowHex()
    {
        _showingHex = true;
        try { HexBox.Text = ColorText.Format(_hsva.ToColor()); }
        finally { _showingHex = false; }
        _hexDirty = false;
    }

    /// Applies text while the picker still owns its original target.
    public void ApplyPendingEdits()
    {
        if (_hexDirty) TakeHex();
        if (_opacityDirty) TakeOpacity();
    }

    /// Flushes visible pickers, including those hosted in a popup, before their owner changes target.
    internal static void ApplyPendingEditsWithin(DependencyObject root)
    {
        // A commit can rebuild the owner's visual tree, so collect the pickers first.
        foreach (var picker in PickersWithin(root).ToList()) picker.ApplyPendingEdits();
    }

    static IEnumerable<ColorPicker> PickersWithin(DependencyObject root)
    {
        if (root is ColorPicker picker) { yield return picker; yield break; }
        if (root is Popup { Child: { } child })
            foreach (var nested in PickersWithin(child)) yield return nested;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var nested in PickersWithin(VisualTreeHelper.GetChild(root, i))) yield return nested;
    }

    /// Drops text replaced by a colour action or an external target update.
    public void DiscardPendingEdits()
    {
        ShowOpacity();
        ShowHex();
    }

    void OnHexTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_showingHex) _hexDirty = true;
    }

    void OnOpacityTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_showingOpacity) _opacityDirty = true;
    }

    void OnOpacityKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) TakeOpacity();
        else if (e.Key == Key.Escape) ShowOpacity();
        else return;
        e.Handled = true;
    }

    void OnOpacityLostFocus(object sender, KeyboardFocusChangedEventArgs e) => TakeOpacity();

    bool CanApplyText()
    {
        if (!IsVisible) return false;
        // Popup visibility and Unloaded can lag behind IsOpen during the closing click.
        for (DependencyObject? parent = this; parent is not null; parent = LogicalTreeHelper.GetParent(parent))
            if (parent is Popup popup && !popup.IsOpen) return false;
        return true;
    }

    void TakeOpacity()
    {
        if (!CanApplyText() || !ShowAlpha) { ShowOpacity(); return; }
        // Only an actual edit may quantize alpha: 0x7F displays as 50 but must stay 0x7F on focus loss.
        if (_opacityDirty && int.TryParse(OpacityBox.Text, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var percent)
            && percent is >= 0 and <= 100)
        {
            var next = _hsva with { A = percent / 100.0 };
            if (next.ToColor() != _hsva.ToColor())
            {
                _opacityDirty = false;
                _hsva = next;
                // Focus may already have moved to HexBox; it must start editing the newly committed colour.
                ShowHex();
                Changed(commit: true);
            }
        }
        ShowOpacity();
    }

    void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        TakeHex();
        e.Handled = true;
    }

    void OnHexLostFocus(object sender, KeyboardFocusChangedEventArgs e) => TakeHex();

    void TakeHex()
    {
        if (!CanApplyText() || !_hexDirty || !ColorText.TryParse(HexBox.Text, out var color))
        {
            ShowHex();
            return;
        }

        var text = ColorText.Format(color);
        _hexDirty = false;
        if (text == Color) { ShowHex(); return; }
        ShowOpacity();
        _hsva = Hsva.FromColor(color) is var next && next.S == 0 ? next with { H = _hsva.H } : next;
        Changed(commit: true);
    }

    void OnRecentDown(object sender, MouseButtonEventArgs e) => _recentPressed = sender as Button;

    void OnRecentLostCapture(object sender, MouseEventArgs e) => _recentPressed = null;

    void OnRecentClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecentSwatch { Hex: var hex } || !ColorText.TryParse(hex, out var color)) return;
        DiscardPendingEdits();
        _recentPressed = null;
        _hsva = Hsva.FromColor(color);
        Changed(commit: true);
    }

    void Changed(bool commit)
    {
        _setting = true;
        try
        {
            Color = ColorText.Format(_hsva.ToColor());
        }
        finally
        {
            _setting = false;
        }

        Show();
        var args = new ColorPickedEventArgs(Color);
        if (commit) ColorCommitted?.Invoke(this, args);
        else ColorChanging?.Invoke(this, args);
    }

    void Commit() => ColorCommitted?.Invoke(this, new ColorPickedEventArgs(Color));

    /// Draws the thumbs, the square's hue, the alpha strip's colour, the swatch, hex and opacity percentage.
    void Show()
    {
        var color = _hsva.ToColor();
        var opaque = MediaColor.FromRgb(color.R, color.G, color.B);
        HueFill.Fill = Frozen(new SolidColorBrush(new Hsva(_hsva.H, 1, 1, 1).ToColor()));
        AlphaFill.Fill = Frozen(new LinearGradientBrush(MediaColor.FromArgb(0, opaque.R, opaque.G, opaque.B), opaque, 0));
        Swatch.Fill = Frozen(new SolidColorBrush(color));
        if (!HexBox.IsKeyboardFocused || !_hexDirty) ShowHex();
        // Layout refreshes preserve pending text; colour actions discard it before changing the colour.
        if (!OpacityBox.IsKeyboardFocused || !_opacityDirty) ShowOpacity();

        Place(SquareThumb, _hsva.S * Square.ActualWidth - 6, (1 - _hsva.V) * Square.ActualHeight - 6);
        Place(HueThumb, (_hsva.H % 360 + 360) % 360 / 360 * HueStrip.ActualWidth - 3, 0);
        Place(AlphaThumb, _hsva.A * AlphaStrip.ActualWidth - 3, 0);
    }

    /// The shared list changed, maybe on another thread: tests open windows on STA threads of their own, and a picker
    /// still loaded when its thread ended stays subscribed. It is shown on the picker's own thread, or not at all.
    void OnRecentChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) ShowRecent();
        else Dispatcher.BeginInvoke(ShowRecent);
    }

    void ShowRecent() => Recent.ItemsSource = RecentColors.Shared.Colors.Select(RecentSwatch.Of).ToList();

    static void Place(UIElement element, double left, double top)
    {
        WpfCanvas.SetLeft(element, left);
        WpfCanvas.SetTop(element, top);
    }

    static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// A recent colour's button: its hex, and a brush of it (WPF reads "#AARRGGBB", layout.yaml writes the alpha
    /// last, so the brush is made here rather than from the text).
    sealed record RecentSwatch(string Hex, Brush Brush)
    {
        public static RecentSwatch Of(string hex)
        {
            ColorText.TryParse(hex, out var color);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return new RecentSwatch(hex, brush);
        }
    }
}

/// Commits text while IsOpen is still true, before WPF hides the picker or moves focus elsewhere.
public sealed class ColorPickerPopup : Popup
{
    static ColorPickerPopup()
    {
        var coerce = IsOpenProperty.GetMetadata(typeof(Popup)).CoerceValueCallback;
        IsOpenProperty.OverrideMetadata(typeof(ColorPickerPopup), new FrameworkPropertyMetadata(false, null,
            (owner, value) =>
            {
                var popup = (ColorPickerPopup)owner;
                var next = coerce?.Invoke(owner, value) ?? value;
                if (popup.IsOpen && next is false && popup.Child is { } child)
                    ColorPicker.ApplyPendingEditsWithin(child);
                return next;
            }));
    }
}
