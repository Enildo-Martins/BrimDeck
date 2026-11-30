using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace BrimDeck;

// One line of text placed so that the outline of its own glyphs is centred in the height it is given, without moving it to a
// whole pixel: the weather page's rows are measured by their ink (dev-docs: weather-page.md, 10.1), and every icon, dot and word
// in a row must lie within half a DIP of the row's middle line. Unlike InkCentredText, which centres a word by the letters as
// one display draws them and weighs thin strokes less, this takes the text's own geometry, descenders and hooks included.
internal sealed class WeatherInkText : FrameworkElement
{
    public TextBlock Text { get; }
    private (string Key, double Top, double Bottom)? _ink;
    // Where the ink's top goes below the element's top, in place of centring it: the large temperature's unit, level with the top
    // of the digits.
    public double? InkTopAt { get; set; }

    public WeatherInkText(TextBlock text)
    {
        Text = text;
        AddVisualChild(text);
        AddLogicalChild(text);
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => Text;
    protected override System.Collections.IEnumerator LogicalChildren => new object[] { Text }.GetEnumerator();

    protected override Size MeasureOverride(Size available)
    {
        Text.Measure(available);
        return Text.DesiredSize;
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (top, bottom) = Ink();
        double height = Text.DesiredSize.Height;
        double y = !double.IsFinite(top) ? (size.Height - height) / 2 : InkTopAt is { } at ? at - top : (size.Height - top - bottom) / 2;
        Text.Arrange(new Rect(0, y, size.Width, height));
        return size;
    }

    // Where the glyphs' outline starts and ends below the top of the text's line.
    public (double Top, double Bottom) Ink()
    {
        string content = Text.Text;
        string key = string.Join('|', content, Text.FontFamily.Source, Text.FontSize, Text.FontWeight, Text.FontStyle);
        if (_ink is { } known && known.Key == key) return (known.Top, known.Bottom);
        if (content.Trim().Length == 0) { _ink = (key, double.NaN, double.NaN); return (double.NaN, double.NaN); }
        var formatted = new FormattedText(content, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Text.FontFamily, Text.FontStyle, Text.FontWeight, FontStretches.Normal), Text.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        // The text's line keeps the font's own height (no LineHeight is set on these words), as FormattedText's does.
        var bounds = formatted.BuildGeometry(new Point()).Bounds;
        var ink = bounds.IsEmpty ? (double.NaN, double.NaN) : (bounds.Top, bounds.Bottom);
        _ink = (key, ink.Item1, ink.Item2);
        return ink;
    }

    // A word of the weather page: the panel font at a size, color and weight.
    public static WeatherInkText Of(string text, double size, string color, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return new WeatherInkText(block);
    }
}
