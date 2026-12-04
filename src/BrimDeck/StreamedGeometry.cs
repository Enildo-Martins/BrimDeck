using System.Windows.Media;

namespace BrimDeck;

// WPF works out the bounds of what an element draws on every render pass in which the element or one under it changed
// (UIElement.GetHitTestBounds), and those of its clip (Visual.Precompute). A PathGeometry is written out to its byte form again each
// time, and a GeometryGroup or CombinedGeometry is first made into a new PathGeometry (a CombinedGeometry combined afresh): while the
// collapsed row redraws every second, and 30 times a second while a session's ring turns, that made megabytes of garbage a second. A
// StreamGeometry is kept in that byte form, so its bounds cost nothing. Outlines and clips that are kept and drawn again and again
// are therefore made into one, frozen: the same figures, fill rule and transform.
internal static class StreamedGeometry
{
    public static Geometry From(Geometry geometry)
    {
        if (geometry is StreamGeometry)
        {
            if (geometry.CanFreeze) geometry.Freeze();
            return geometry;
        }
        var path = PathGeometry.CreateFromGeometry(geometry);
        var stream = new StreamGeometry { FillRule = path.FillRule };
        using (var context = stream.Open())
            foreach (var figure in path.Figures)
            {
                context.BeginFigure(figure.StartPoint, figure.IsFilled, figure.IsClosed);
                foreach (var segment in figure.Segments)
                {
                    bool stroked = segment.IsStroked, smooth = segment.IsSmoothJoin;
                    switch (segment)
                    {
                        case LineSegment line: context.LineTo(line.Point, stroked, smooth); break;
                        case PolyLineSegment lines: context.PolyLineTo(lines.Points, stroked, smooth); break;
                        case BezierSegment bezier: context.BezierTo(bezier.Point1, bezier.Point2, bezier.Point3, stroked, smooth); break;
                        case PolyBezierSegment beziers: context.PolyBezierTo(beziers.Points, stroked, smooth); break;
                        case QuadraticBezierSegment quadratic: context.QuadraticBezierTo(quadratic.Point1, quadratic.Point2, stroked, smooth); break;
                        case PolyQuadraticBezierSegment quadratics: context.PolyQuadraticBezierTo(quadratics.Points, stroked, smooth); break;
                        case ArcSegment arc: context.ArcTo(arc.Point, arc.Size, arc.RotationAngle, arc.IsLargeArc, arc.SweepDirection, stroked, smooth); break;
                        // A kind of segment WPF may add later: the geometry is kept as it was given.
                        default:
                            if (geometry.CanFreeze) geometry.Freeze();
                            return geometry;
                    }
                }
            }
        if (path.Transform is { } transform && !transform.Value.IsIdentity) stream.Transform = new MatrixTransform(transform.Value);
        stream.Freeze();
        return stream;
    }
}
