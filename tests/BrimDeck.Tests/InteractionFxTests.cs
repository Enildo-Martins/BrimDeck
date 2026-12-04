using BrimDeck.Core;

// Where the hover mark is drawn: on a control's visible shape, not on its box.
internal static class InteractionFxTests
{
    internal static void Run(Action<string, bool> check)
    {
        static DipRect R(double x, double y, double w, double h) => new(x, y, w, h);
        static bool Near(DipRect a, DipRect b, double e = .01) => Math.Abs(a.X - b.X) < e && Math.Abs(a.Y - b.Y) < e && Math.Abs(a.Width - b.Width) < e && Math.Abs(a.Height - b.Height) < e;

        // A transparent icon button 32 x 28 around an 18 DIP glyph: the mark goes on the glyph, not on the box.
        var glyphButton = new FxNode
        {
            Kind = FxNodeKind.Border, Box = R(0, 0, 32, 28), HasBackground = true, Children =
            {
                new FxNode { Kind = FxNodeKind.Container, Box = R(4, 2, 24, 24), Children =
                {
                    new FxNode { Kind = FxNodeKind.Ink, Box = R(7, 5, 18, 18), Ink = R(8.5, 6.5, 15, 15), Paints = true },
                    // The countdown ring, hidden while the sync is not counting.
                    new FxNode { Kind = FxNodeKind.Ink, Box = R(4, 2, 24, 24), Paints = true, Visible = false }
                } }
            }
        };
        var glyph = FxShapes.Resolve(glyphButton, R(0, 0, 32, 28));
        check("A transparent wide button is marked on its glyph, with a little room", glyph.Source == FxShapeSource.Ink && glyph.Bounds.Width < glyphButton.Box.Width);
        // A panel icon button: the hover layer its template shows is where the mark goes, with its corner.
        var iconButton = new FxNode
        {
            Kind = FxNodeKind.Container, Box = R(0, 0, 28, 24), Children =
            {
                new FxNode { Name = "HoverLayer", Kind = FxNodeKind.Border, Box = R(0, 0, 28, 24), Radius = 5, HasBackground = true, Element = "hover" },
                new FxNode { Name = "Chrome", Kind = FxNodeKind.Border, Box = R(0, 0, 28, 24), Radius = 5, HasBackground = true,
                    Children = { new FxNode { Kind = FxNodeKind.Ink, Box = R(6, 4, 16, 16), Paints = true } } }
            }
        };
        var icon = FxShapes.Resolve(iconButton, R(0, 0, 28, 24));
        check("A button with a hover layer is marked on that layer, with its corner", icon is { Source: FxShapeSource.HoverLayer, Radius: 5, Element: "hover" } && Near(icon.Bounds, R(0, 0, 28, 24)));
        check("A hidden hover layer is passed over", FxShapes.Resolve(new FxNode
        {
            Kind = FxNodeKind.Container, Box = R(0, 0, 28, 24), Children =
            {
                new FxNode { Name = "HoverLayer", Kind = FxNodeKind.Border, Box = R(0, 0, 28, 24), Radius = 5, Visible = false },
                new FxNode { Kind = FxNodeKind.Ink, Box = R(6, 4, 16, 16), Paints = true }
            }
        }, R(0, 0, 28, 24)).Source == FxShapeSource.Ink);
        check("A control that draws nothing has no shape", FxShapes.Resolve(new FxNode { Kind = FxNodeKind.Container, Box = R(0, 0, 20, 20) }, R(0, 0, 20, 20)).IsEmpty);
        var half = FxShapes.Snap(R(6, 0, 36, 36), 1.75, 1.75);
        check("A shape on half pixels keeps its width in device pixels (175 percent: 63, not 64)", Math.Abs(half.Width * 1.75 - 63) < 1e-9 && Math.Abs(half.Height * 1.75 - 63) < 1e-9);
        check("Clipped to the viewport; nothing when outside it", Near(FxShapes.Clip(R(0, 90, 50, 20), R(0, 0, 100, 100)), R(0, 90, 50, 10)) && FxShapes.Clip(R(0, 120, 50, 20), R(0, 0, 100, 100)).Width == 0);
    }
}
