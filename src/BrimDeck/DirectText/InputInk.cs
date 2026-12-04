using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace BrimDeck;

// An adorner on the scroll content stays inside the input's viewport, below the native
// caret. Only the glyph ink is replaced. WPF still edits, scrolls, selects and handles IME.
internal sealed class InputInk : Adorner
{
    private static readonly ConditionalWeakTable<Control, InputInk> Active = new();
    private readonly Control _box;
    private readonly AdornerLayer _layer;
    private Brush _foreground;
    private bool _pending, _retried;
    private (double X, double Y)? _fromCorner;
    private (Typeface Face, double Size, double Dpi, double Baseline)? _metrics;
    private readonly Dictionary<DirectTextRenderer.RasterKey, ImageSource> _lines = [];
    private DrawingGroup? _shown;
    private readonly DrawingGroup _multiline = new();

    static InputInk()
    {
        foreach (var type in new[] { typeof(TextBox), typeof(PasswordBox) })
        {
            Control.ForegroundProperty.OverrideMetadata(type, new FrameworkPropertyMetadata(Control.ForegroundProperty.GetMetadata(type).DefaultValue, null, CoerceInk));
        }
    }

    private static readonly System.ComponentModel.DependencyPropertyDescriptor[] Appearance =
        new[] { Control.FontFamilyProperty, Control.FontSizeProperty, Control.FontWeightProperty, Control.FontStyleProperty,
            Control.FontStretchProperty, Control.BackgroundProperty, FrameworkElement.FlowDirectionProperty }
        .Select(property => System.ComponentModel.DependencyPropertyDescriptor.FromProperty(property, typeof(Control))).ToArray();

    private void AppearanceChanged(object? sender, EventArgs args) => InvalidateVisual();

    private static bool _registered;
    internal static void Register()
    {
        if (_registered) return;
        _registered = true;
        foreach (var type in new[] { typeof(TextBox), typeof(PasswordBox) })
            EventManager.RegisterClassHandler(type, FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Attach((Control)s)));
    }

    // The offscreen comparison subscribes only while measuring. The running app retains no timing samples.
    internal Action<int, int, double, DirectLayout>? MeasuredLine { get; set; }
    internal Action<double, Color?>? MeasuredFrame { get; set; }
    internal int RetriedFrames { get; private set; }

    private static object CoerceInk(DependencyObject d, object value)
    {
        if (d is Control box && Active.TryGetValue(box, out var ink) && value is Brush brush)
        {
            ink._foreground = brush;
            ink.InvalidateVisual();
            return Brushes.Transparent;
        }
        return value;
    }

    internal static InputInk? Attach(Control box)
    {
        if (Active.TryGetValue(box, out var existing)) return existing;
        if (box.Foreground == null) return null;
        if (box.Template?.FindName("PART_ContentHost", box) is not ScrollViewer { Content: UIElement view }) return null;
        if (AdornerLayer.GetAdornerLayer(view) is not { } layer) return null;
        var ink = new InputInk(box, view, layer);
        Active.Add(box, ink);
        layer.Add(ink);
        box.CoerceValue(Control.ForegroundProperty);
        return ink;
    }

    private InputInk(Control box, UIElement view, AdornerLayer layer) : base(view)
    {
        _box = box; _layer = layer; _foreground = box.Foreground;
        IsHitTestVisible = false; Focusable = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        if (box is TextBox text)
        {
            text.TextChanged += Edited;
            text.SelectionChanged += Selection;
        }
        if (box is PasswordBox password) password.PasswordChanged += Changed;
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Scrolled));
        box.Unloaded += Detached;
        box.SizeChanged += Resized;
        foreach (var property in Appearance) property.AddValueChanged(box, AppearanceChanged);
    }

    private void Detached(object sender, RoutedEventArgs e)
    {
        if (_box is TextBox text) { text.TextChanged -= Edited; text.SelectionChanged -= Selection; }
        if (_box is PasswordBox password) password.PasswordChanged -= Changed;
        _box.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Scrolled));
        _box.Unloaded -= Detached;
        _box.SizeChanged -= Resized;
        foreach (var property in Appearance) property.RemoveValueChanged(_box, AppearanceChanged);
        CompositionTarget.Rendering -= BeforeFrame;
        LayoutUpdated -= PaintAfterLayout;
        _layer.Remove(this);
        Active.Remove(_box);
        _box.CoerceValue(Control.ForegroundProperty);
        _lines.Clear(); _shown = null;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    private void Resized(object sender, SizeChangedEventArgs e) => InvalidateVisual();
    private void Scrolled(object sender, ScrollChangedEventArgs e) => InvalidateVisual();
    private void Selection(object sender, RoutedEventArgs e) => InvalidateVisual();
    private void Changed(object sender, RoutedEventArgs e) => Schedule();
    private void Edited(object sender, TextChangedEventArgs e)
    {
        _retried = false;
        if (_box is TextBox { AcceptsReturn: true } or TextBox { TextWrapping: not TextWrapping.NoWrap }) Schedule();
        else InvalidateVisual();
    }

    private void Schedule()
    {
        if (_pending) return;
        _pending = true;
        CompositionTarget.Rendering += BeforeFrame;
    }

    private void BeforeFrame(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= BeforeFrame;
        _pending = false;
        _box.UpdateLayout();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_box is TextBox { AcceptsReturn: true } or TextBox { TextWrapping: not TextWrapping.NoWrap })
        {
            // An automatic scrollbar can trigger another measure pass after the
            // adorner's arrange. Populate the retained drawing once both have settled.
            dc.DrawDrawing(_multiline);
            LayoutUpdated -= PaintAfterLayout;
            LayoutUpdated += PaintAfterLayout;
            return;
        }
        Paint(dc);
    }

    private void PaintAfterLayout(object? sender, EventArgs e)
    {
        LayoutUpdated -= PaintAfterLayout;
        using var dc = _multiline.Open();
        Paint(dc);
    }

    private void Paint(DrawingContext dc)
    {
        if (!ReferenceEquals(_box.Foreground, Brushes.Transparent)) return;
        var grid = PixelGrid.Of(this, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (_foreground is not SolidColorBrush brush || _box.FontStretch != FontStretches.Normal || _box is PasswordBox || _box is TextBox field && (field.FlowDirection == FlowDirection.RightToLeft ||
            field.Text.Length > 2048 || field.Text.Contains('\t') || field.Text.Any(c => c is >= '\u0590' and <= '\u08ff')))
        {
            // WPF already shapes password masks, tab stops, bidirectional runs and long scrolled lines.
            // Reuse the visible glyphs and their native positions. Never read the password.
            var background = _box is TextBox { SelectionLength: 0 } || _box is PasswordBox { IsKeyboardFocusWithin: false }
                ? TextSurface.Behind(AdornedElement) : null;
            PaintNativeRuns(dc, AdornedElement, grid, _foreground, background);
            return;
        }
        long started = MeasuredFrame == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        var box = (TextBox)_box;
        if (box.Template.FindName("PART_ContentHost", box) is not FrameworkElement host || box.Text.Length == 0)
        { _shown = null; _lines.Clear(); return; }
        bool multi = box.AcceptsReturn || box.TextWrapping != TextWrapping.NoWrap;
        int first = multi ? box.GetFirstVisibleLineIndex() : 0, last = multi ? box.GetLastVisibleLineIndex() : 0;
        if (first < 0 || last < first || multi && last >= box.LineCount) { Retry(dc); return; }
        double dpi = VisualTreeHelper.GetDpi(box).PixelsPerDip;
        var face = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch);
        if (_metrics is not { } m || m.Face != face || m.Size != box.FontSize || m.Dpi != dpi)
            _metrics = (face, box.FontSize, dpi, new FormattedText("国A", System.Globalization.CultureInfo.CurrentUICulture,
                box.FlowDirection, face, box.FontSize, brush, dpi).Baseline);
        var drawing = new DrawingGroup();
        var used = new Dictionary<DirectTextRenderer.RasterKey, ImageSource>();
        var ground = box.SelectionLength == 0 ? TextSurface.Behind(AdornedElement) : null;
        using (var lines = drawing.Open())
        {
            lines.PushClip(new RectangleGeometry(new Rect(host.TranslatePoint(new Point(), this), host.RenderSize)));
            for (int line = first; line <= last; line++)
            {
                int start = multi ? box.GetCharacterIndexFromLineIndex(line) : 0;
                if (start < 0 || start > box.Text.Length) { Retry(dc); return; }
                var rect = box.GetRectFromCharacterIndex(start);
                var corner = host.TranslatePoint(new Point(-box.HorizontalOffset, -box.VerticalOffset), this);
                Point at;
                if (!rect.IsEmpty && double.IsFinite(rect.X))
                {
                    at = box.TranslatePoint(rect.TopLeft, this);
                    if (!multi) _fromCorner = (at.X - corner.X, at.Y - corner.Y);
                }
                else if (!multi && _fromCorner is { } offset) at = new Point(corner.X + offset.X, corner.Y + offset.Y);
                else { Retry(dc); return; }
                string value = multi ? box.GetLineText(line).TrimEnd('\r', '\n') : box.Text;
                if (value.Length == 0) continue;
                var request = new LayoutRequest(value, new TextStyle(box.FontFamily.Source, (float)box.FontSize, box.FontWeight.ToOpenTypeWeight(), box.FontStyle != FontStyles.Normal));
                var renderer = DirectTextRenderer.Current;
                var layout = renderer.Layout(request);
                var image = TextImage.At(layout, request, grid, at.X, at.Y + _metrics.Value.Baseline - layout.Baseline, brush.Color, false);
                var key = image.Key with { Background = ground };
                if (!_lines.TryGetValue(key, out var bitmap)) bitmap = BrowserRaster.Render(key, layout, brush.Color, ground, preserveAdvances: true);
                MeasuredLine?.Invoke(start, value.Length, at.X, layout);
                used[key] = bitmap;
                lines.DrawImage(bitmap, image.Destination);
            }
            lines.Pop();
        }
        _lines.Clear();
        foreach (var item in used) _lines.Add(item.Key, item.Value);
        _shown = drawing;
        dc.PushOpacity(brush.Opacity);
        dc.DrawDrawing(drawing);
        dc.Pop();
        MeasuredFrame?.Invoke(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, ground);
    }

    private void Retry(DrawingContext dc)
    {
        if (_shown != null)
        {
            RetriedFrames++;
            dc.DrawDrawing(_shown);
        }
        if (!_retried && _box.IsVisible) { _retried = true; Schedule(); }
    }

    private void PaintNativeRuns(DrawingContext dc, Visual visual, PixelGrid grid, Brush brush, Color? ground)
    {
        if (VisualTreeHelper.GetDrawing(visual) is { } drawing)
            GlyphPaint.Copy(dc, drawing, grid, visual.TransformToAncestor(AdornedElement).Transform(new Point()), ground, true, brush);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
            PaintNativeRuns(dc, (Visual)VisualTreeHelper.GetChild(visual, i), grid, brush, ground);
    }
}
