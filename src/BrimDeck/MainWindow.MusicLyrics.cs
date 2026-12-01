using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;

namespace BrimDeck;

public partial class MainWindow
{
    // Player / lyrics column split (MusicLayout.DefaultInfoShare). Session only; the drag grip writes it.
    private double _musicInfoShare = MusicLayout.DefaultInfoShare;
    private FrameworkElement? _musicSplitInfo, _musicSplitLyrics;
    // Beside the cover the titles take what the cover leaves of the information column (MusicColumns), so a drag resizes them.
    private FrameworkElement? _musicSplitTitles;
    private double _musicSplitTitlesTrim;
    // The cover sizes the page was built with; a drag that ends with other sizes builds the page again.
    private (double Above, double Beside) _musicSplitCover;
    private Border? _musicSplitGrip;
    private double _musicSplitBody, _musicSplitBarsClear;
    private bool _musicSplitDrag;
    private double _musicSplitStartX, _musicSplitStartShare;

    // The timed lyrics (BuildTimedLyrics): the current line, wrapped over up to WrapLines rows, and under it the lines after it,
    // as many as the window holds. _lyricNext is the first of them, the one that becomes the current line.
    private FrameworkElement? _lyricCurrHost, _lyricNextHost;
    private TranslateTransform? _lyricNextShift;
    private ScaleTransform? _lyricCurrScale;
    private SolidColorBrush? _lyricCurrBrush, _lyricNextBrush;
    private readonly List<TextBlock> _lyricAfter = [];
    private string _lyricShown = "";
    private string _lyricPendingCurr = "";
    private IReadOnlyList<string> _lyricPendingAfter = [];
    private bool _lyricAdvancing;
    private double _lyricDimLine, _lyricCurLine, _lyricCurHeight, _lyricViewHeight;
    private Color _lyricDimColor, _lyricCurColor;

    private FrameworkElement LyricHost(FrameworkElement child, out TranslateTransform shift, out ScaleTransform scale)
    {
        scale = new ScaleTransform(1, 1);
        shift = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(shift);
        return new Grid
        {
            Height = child.Height,
            ClipToBounds = false,
            Children = { child },
            RenderTransform = group,
            RenderTransformOrigin = new Point(0, 0),
        };
    }

    // Sizes the current host to the wrapped text (1..wrapLines rows), so the lines after it sit tight underneath, and shows the
    // lines after it that fit whole in the window: a current line of fewer rows leaves room for more of them.
    private void FitLyricCurrentHost()
    {
        if (_lyricCurrent is null || _lyricCurrHost is null || _lyricCurLine <= 0) return;
        double width = _lyricCurrHost.ActualWidth;
        if (width <= 0) width = _lyricCurrent.ActualWidth;
        if (width > 0)
        {
            double measured = _lyricCurrent.MeasureWrapHeight(width);
            double height = measured > 0 ? Math.Clamp(Math.Ceiling(measured), _lyricCurLine, _lyricCurHeight) : _lyricCurLine;
            if (Math.Abs(_lyricCurrHost.Height - height) >= .5) { _lyricCurrent.Height = height; _lyricCurrHost.Height = height; }
        }
        FitLyricAfter();
    }
    private void FitLyricAfter()
    {
        double top = _lyricCurrHost?.Height ?? _lyricCurHeight;
        for (int i = 0; i < _lyricAfter.Count; i++)
            _lyricAfter[i].Visibility = top + (i + 1) * _lyricDimLine <= _lyricViewHeight + .5 ? Visibility.Visible : Visibility.Hidden;
    }

    private TextBlock LyricNeighbor(SolidColorBrush brush, double size, double lineHeight, TextAlignment align)
    {
        var block = new TextBlock
        {
            FontSize = size,
            Foreground = brush,
            Height = lineHeight,
            LineHeight = lineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = align,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return block;
    }

    // The current line (wrapped over 2–3 rows) at the top of a window that holds `after` lines more under it at its full
    // height; a current line of fewer rows shows more of the lines after it (FitLyricAfter). No line before the current one.
    private FrameworkElement BuildTimedLyrics(MusicMetrics c, double currentFont, double currentLine,
        int wrapLines, int after, TextAlignment align, Visibility visibility)
    {
        _lyricAdvancing = false;
        wrapLines = Math.Clamp(Math.Max(2, wrapLines), 2, 3);
        after = Math.Max(0, after);
        _lyricDimLine = c.LyricLine;
        _lyricCurLine = currentLine;
        _lyricCurHeight = currentLine * wrapLines;
        _lyricViewHeight = _lyricCurHeight + after * _lyricDimLine;
        _lyricDimColor = ((SolidColorBrush)UI.Brush(Look.Secondary)).Color;
        _lyricCurColor = (LyricInk as SolidColorBrush)?.Color ?? ((SolidColorBrush)UI.Brush(Look.Primary)).Color;
        _lyricCurrBrush = new SolidColorBrush(_lyricCurColor);
        _lyricNextBrush = new SolidColorBrush(_lyricDimColor);

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        _lyricNext = null; _lyricAfter.Clear();
        _lyricCurrHost = _lyricNextHost = null;
        _lyricNextShift = null;

        _lyricCurrent = new MusicMarquee
        {
            FontSize = currentFont,
            Height = currentLine,
            FontWeight = FontWeights.SemiBold,
            CenterWhenFits = align == TextAlignment.Center,
            Wrap = true,
            WrapLines = wrapLines,
            ScrollAllowed = false,
            Foreground = _lyricCurrBrush,
            Backdrop = Look.MarqueeBackdrop,
            InkFade = Look.InkFade,
        };
        _lyricCurrHost = LyricHost(_lyricCurrent, out _, out _lyricCurrScale);
        _lyricCurrHost.SizeChanged += (_, _) => { if (!_lyricAdvancing) FitLyricCurrentHost(); };
        stack.Children.Add(_lyricCurrHost);

        // As many lines as fit under a current line of one row; those that do not fit under the current one stay hidden.
        int lines = after == 0 ? 0 : Math.Max(after, (int)Math.Floor((_lyricViewHeight - _lyricCurLine) / _lyricDimLine + 1e-9));
        if (lines > 0)
        {
            var rest = new StackPanel();
            for (int i = 0; i < lines; i++)
            {
                // The first takes its own brush, which turns to the current line's color as it moves up (BeginLyricHandoff).
                var line = LyricNeighbor(i == 0 ? _lyricNextBrush : (SolidColorBrush)UI.Brush(Look.Secondary), c.Lyric, c.LyricLine, align);
                _lyricAfter.Add(line); rest.Children.Add(line);
            }
            _lyricNext = _lyricAfter[0];
            _lyricNextHost = LyricHost(rest, out _lyricNextShift, out _);
            _lyricNextHost.Height = double.NaN;
            stack.Children.Add(_lyricNextHost);
        }

        var view = new Border
        {
            Height = _lyricViewHeight,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = visibility,
            ClipToBounds = true,
            Child = new Grid { Children = { stack } },
        };
        AutomationProperties.SetName(view, Loc.T("歌词", "Lyrics"));
        _lyricShown = "";
        FitLyricAfter();
        return view;
    }

    // Karaoke while the line holds; on a change, the current line fades and the lines after it move up, the first of them
    // taking the current line's place.
    private void UpdateTimedLyrics(string current, IReadOnlyList<string> after, IReadOnlyList<LyricWord>? words, LyricSweep sweep)
    {
        if (_lyricCurrent is null) return;
        if (_lyricAdvancing)
        {
            _lyricPendingCurr = current;
            _lyricPendingAfter = after;
            return;
        }

        bool changed = current != _lyricShown;
        bool advance = changed && _lyricShown.Length > 0 && current.Length > 0 && Animates
            && _lyricNextShift is not null && _lyricCurrHost is not null;

        if (!changed)
        {
            SetLyricAfter(after);
            _lyricCurrent.Karaoke(words, Animated(sweep));
            return;
        }

        if (!advance)
        {
            ApplyLyricTexts(current, after);
            _lyricShown = current;
            ResetLyricMotion();
            _lyricCurrent.Karaoke(words, Animated(sweep));
            return;
        }

        BeginLyricHandoff(current, after);
    }

    private void SetLyricAfter(IReadOnlyList<string> after)
    {
        for (int i = 0; i < _lyricAfter.Count; i++)
        {
            string text = i < after.Count ? after[i] : "";
            if (_lyricAfter[i].Text != text) _lyricAfter[i].Text = text;
        }
    }

    private void ApplyLyricTexts(string current, IReadOnlyList<string> after)
    {
        _lyricCurrent!.Text = current;
        SetLyricAfter(after);
        FitLyricCurrentHost();
    }

    private void BeginLyricHandoff(string current, IReadOnlyList<string> after)
    {
        _lyricAdvancing = true;
        _lyricPendingCurr = current;
        _lyricPendingAfter = after;
        if (_lyricNext is not null)
        {
            _lyricNext.Text = current;
            _lyricNext.FontWeight = FontWeights.SemiBold;
        }
        _lyricCurrent!.Karaoke(null, default);

        int ms = Soft.Short;
        double leave = -Math.Max(_lyricCurLine, _lyricCurrHost?.Height ?? _lyricCurHeight);
        // The lines move up into the room the current line leaves: those hidden below come into the window as they rise.
        foreach (var line in _lyricAfter) line.Visibility = Visibility.Visible;

        if (_lyricCurrHost is not null)
            Soft.Glide(_lyricCurrHost, UIElement.OpacityProperty, 0, true, Soft.Quick);
        Soft.Glide(_lyricCurrBrush!, _lyricDimColor, true, Soft.Quick);
        Soft.Glide(_lyricNextBrush!, _lyricCurColor, true, ms);

        var shift = _lyricNextShift!;
        SetImmediate(shift, TranslateTransform.YProperty, leave);
        var anim = new DoubleAnimation(0, leave, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = Soft.Out,
            FillBehavior = FillBehavior.Stop,
        };
        anim.Completed += (_, _) => FinishLyricHandoff();
        shift.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private void FinishLyricHandoff()
    {
        if (!_lyricAdvancing || _lyricCurrent is null) { _lyricAdvancing = false; return; }
        _lyricAdvancing = false;
        // At the end of the move each line after the first stands where the line before it stood, and shows the line it is
        // to show under the new current line. It settles under the new current line from there; a line whose words were not
        // on screen (the last, or one that was hidden below) fades in instead.
        ApplyLyricTexts(_lyricPendingCurr, _lyricPendingAfter);
        _lyricShown = _lyricPendingCurr;
        ResetLyricMotion();
        if (!Animates) return;
        if (_lyricCurrScale is not null)
        {
            _lyricCurrScale.ScaleX = _lyricCurrScale.ScaleY = Soft.Shrunk;
            Soft.Glide(_lyricCurrScale, ScaleTransform.ScaleXProperty, 1, true, Soft.Quick);
            Soft.Glide(_lyricCurrScale, ScaleTransform.ScaleYProperty, 1, true, Soft.Quick);
        }
        double top = _lyricCurrHost?.Height ?? _lyricCurLine, from = _lyricDimLine - top;
        if (_lyricNextShift is not null && Math.Abs(from) >= .5)
        {
            SetImmediate(_lyricNextShift, TranslateTransform.YProperty, from);
            Soft.Glide(_lyricNextShift, TranslateTransform.YProperty, 0, true, Soft.Quick);
        }
        for (int i = 0; i < _lyricAfter.Count; i++)
        {
            var line = _lyricAfter[i];
            if (line.Visibility != Visibility.Visible || line.Text.Length == 0) continue;
            // This line's words were on the line after it, which the move left at (i + 1) lines from the window's top.
            bool wasShown = i + 1 < _lyricAfter.Count && (i + 1) * _lyricDimLine < _lyricViewHeight - .5;
            if (wasShown) continue;
            line.Opacity = 0;
            Soft.Glide(line, UIElement.OpacityProperty, 1, true, Soft.Quick);
        }
    }

    private void ResetLyricMotion()
    {
        if (_lyricNextShift is not null) SetImmediate(_lyricNextShift, TranslateTransform.YProperty, 0d);
        if (_lyricCurrScale is not null)
        {
            SetImmediate(_lyricCurrScale, ScaleTransform.ScaleXProperty, 1d);
            SetImmediate(_lyricCurrScale, ScaleTransform.ScaleYProperty, 1d);
        }
        if (_lyricCurrHost is not null) SetImmediate(_lyricCurrHost, UIElement.OpacityProperty, 1d);
        foreach (var line in _lyricAfter) SetImmediate(line, UIElement.OpacityProperty, 1d);
        if (_lyricCurrBrush is not null)
        {
            Soft.Glide(_lyricCurrBrush, _lyricCurColor, false);
            if (_lyricCurrent is not null) _lyricCurrent.Foreground = _lyricCurrBrush;
        }
        if (_lyricNextBrush is not null) Soft.Glide(_lyricNextBrush, _lyricDimColor, false);
        if (_lyricNext is not null)
        {
            _lyricNext.FontWeight = FontWeights.Normal;
            _lyricNext.Foreground = _lyricNextBrush;
        }
        FitLyricAfter();
    }

    private FrameworkElement MusicLyricsSplitGrip(MusicLayout layout, MusicColumns columns, double inset, bool cover)
    {
        var line = new Border
        {
            Width = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(1),
            Background = UI.Brush(Look.Hairline),
            IsHitTestVisible = false,
        };
        var grip = new Border
        {
            Width = 14,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(columns.InfoWidth + columns.DividerGap - 6.5, inset, 0, inset),
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeWE,
            Child = line,
        };
        AutomationProperties.SetName(grip, Loc.T("调整歌词栏宽度", "Resize lyrics column"));
        void Paint(bool lit)
        {
            line.Width = _musicSplitDrag || lit ? 2 : 1;
            line.Background = UI.Brush(_musicSplitDrag ? Look.Accent : lit ? Look.Track : Look.Hairline);
        }
        grip.MouseEnter += (_, _) => Paint(true);
        grip.MouseLeave += (_, _) => { if (!_musicSplitDrag) Paint(false); };
        grip.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragPress = null;
            _musicSplitDrag = true;
            _musicSplitStartX = e.GetPosition(grip.Parent as IInputElement ?? grip).X;
            _musicSplitStartShare = _musicInfoShare;
            _musicSplitBody = layout.BodyWidth;
            Paint(true);
            grip.CaptureMouse();
            e.Handled = true;
        };
        grip.MouseMove += (_, e) =>
        {
            if (!_musicSplitDrag || e.LeftButton != MouseButtonState.Pressed) return;
            double x = e.GetPosition(grip.Parent as IInputElement ?? grip).X;
            double share = MusicLayout.ClampInfoShare(_musicSplitStartShare + (x - _musicSplitStartX) / Math.Max(1, _musicSplitBody));
            if (Math.Abs(share - _musicInfoShare) < .002) return;
            _musicInfoShare = share;
            ApplyMusicLyricsSplit(layout.Columns(true, cover, _musicInfoShare), inset);
            e.Handled = true;
        };
        grip.MouseLeftButtonUp += (_, e) =>
        {
            if (!_musicSplitDrag) return;
            _musicSplitDrag = false;
            grip.ReleaseMouseCapture();
            Paint(grip.IsMouseOver);
            e.Handled = true;
        };
        grip.LostMouseCapture += (_, _) =>
        {
            _musicSplitDrag = false;
            Paint(grip.IsMouseOver);
            // The cover above the titles, or beside them, follows the column's width: once the drag ends, a split that gives it
            // another size or place builds the page again.
            Dispatcher.BeginInvoke(() =>
            {
                if (_musicSplitGrip != grip || !IsMusicPage) return;
                var settled = layout.Columns(true, cover, _musicInfoShare);
                if ((settled.Cover, settled.SideCover) == _musicSplitCover) return;
                _musicRenderKey = ""; RenderMusic();
            });
        };
        _musicSplitGrip = grip;
        return grip;
    }

    private void ApplyMusicLyricsSplit(MusicColumns columns, double inset)
    {
        if (_musicSplitInfo is { } info) info.Width = columns.InfoWidth;
        if (_musicSplitTitles is { } titles) titles.Width = Math.Max(0, columns.InfoWidth - _musicSplitTitlesTrim);
        if (_musicSplitLyrics is { } lyrics)
        {
            lyrics.Width = Math.Max(0, columns.LyricsWidth - _musicSplitBarsClear);
            lyrics.Margin = new Thickness(columns.LyricsX, 0, 0, 0);
        }
        if (_musicSplitGrip is { } grip)
            grip.Margin = new Thickness(columns.InfoWidth + columns.DividerGap - 6.5, inset, 0, inset);
    }
}
