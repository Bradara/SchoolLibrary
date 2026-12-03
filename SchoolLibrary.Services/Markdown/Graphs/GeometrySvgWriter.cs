using System.Globalization;
using System.Net;
using System.Text;

namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>
/// Draws a <see cref="GeometrySpec"/> as an inline SVG figure with the same scale on both axes (a circle
/// stays round): polygons, segments, lines, rays, circles, angle marks (a square for a right angle),
/// the points with their names and, when asked, a grid with axes. The view fits the drawing. Every
/// number is written by this class and every text is HTML-encoded; the colors come from CSS classes,
/// so the drawing follows the site's theme.
/// </summary>
public static class GeometrySvgWriter
{
    private const double MaxWidth = 560;
    private const double MaxHeight = 420;
    private const double Margin = 26;
    private const double AxisMargin = 44;
    private const double PointRadius = 3;
    private const double AngleRadius = 22;

    public static string Write(GeometrySpec spec, int index)
    {
        var view = View.Fit(spec);
        var clipId = $"sl-geometry-{index}-clip";
        var centroid = Centroid(spec, view);

        var svg = new StringBuilder();
        svg.Append("<figure class=\"sl-graph sl-geometry\">");

        if (!string.IsNullOrWhiteSpace(spec.Title))
        {
            svg.Append("<figcaption class=\"sl-graph-title\">").Append(Encode(spec.Title)).Append("</figcaption>");
        }

        svg.Append($"<svg class=\"sl-graph-svg sl-geometry-svg\" viewBox=\"0 0 {N(view.Width)} {N(view.Height)}\" style=\"width: {N(view.Width)}px\" role=\"img\" aria-label=\"")
            .Append(Encode(Describe(spec))).Append("\">");
        svg.Append($"<defs><clipPath id=\"{clipId}\"><rect x=\"{N(view.Left)}\" y=\"{N(view.Top)}\" width=\"{N(view.PlotWidth)}\" height=\"{N(view.PlotHeight)}\"/></clipPath></defs>");

        if (spec.Axes)
        {
            WriteGrid(svg, view);
        }

        svg.Append($"<g clip-path=\"url(#{clipId})\">");
        var series = 0;
        var colors = new Dictionary<object, int>();
        foreach (var figure in spec.Figures)
        {
            colors[figure] = series++ % 6 + 1;
        }

        foreach (var circle in spec.Circles)
        {
            colors[circle] = series++ % 6 + 1;
        }

        // Fills first, so every line stays on top of them
        foreach (var figure in spec.Figures.Where(f => f.Kind == GeometryLineKind.Polygon))
        {
            svg.Append($"<polygon class=\"geo-fill s{colors[figure]}\" points=\"{Points(figure.Points, view)}\"/>");
        }

        foreach (var circle in spec.Circles)
        {
            svg.Append($"<circle class=\"geo-line s{colors[circle]}\" cx=\"{N(view.X(circle.Center.X))}\" cy=\"{N(view.Y(circle.Center.Y))}\" r=\"{N(circle.Radius * view.Scale)}\"/>");
        }

        foreach (var figure in spec.Figures)
        {
            WriteFigure(svg, figure, view, colors[figure]);
        }

        svg.Append("</g>");

        foreach (var angle in spec.Angles)
        {
            WriteAngle(svg, angle, view);
        }

        foreach (var figure in spec.Figures.Where(f => f.Label != null))
        {
            WriteFigureLabel(svg, figure, view, centroid);
        }

        foreach (var point in spec.Points)
        {
            var (px, py) = (view.X(point.X), view.Y(point.Y));
            svg.Append($"<circle class=\"point\" cx=\"{N(px)}\" cy=\"{N(py)}\" r=\"{N(PointRadius)}\"/>");

            var (dx, dy) = Away(px, py, centroid, (-0.7, -0.7));
            WriteText(svg, "point-label", px + dx * 13, py + dy * 13, dx, point.Name);
        }

        svg.Append("</svg></figure>");
        return svg.ToString();
    }

    /// <summary>The error box shown instead of a drawing that cannot be made.</summary>
    public static string WriteError(string source, string reason) =>
        "<div class=\"sl-graph-error\"><p class=\"sl-graph-message\">Чертежът не може да се направи: "
        + Encode(reason) + "</p><pre>" + Encode(source) + "</pre></div>";

    private static void WriteFigure(StringBuilder svg, GeometryFigure figure, View view, int color)
    {
        var (a, b) = (figure.Points[0], figure.Points[^1]);
        switch (figure.Kind)
        {
            case GeometryLineKind.Polygon:
                svg.Append($"<polygon class=\"geo-line s{color}\" points=\"{Points(figure.Points, view)}\"/>");
                return;
            case GeometryLineKind.Segment:
                Line(svg, view.X(a.X), view.Y(a.Y), view.X(b.X), view.Y(b.Y), color);
                return;
        }

        // A line or a ray goes on past the view; the clip path cuts it at the frame
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        var far = 4 * (view.WorldWidth + view.WorldHeight) / length;
        var start = figure.Kind == GeometryLineKind.Line ? (a.X - dx * far, a.Y - dy * far) : (a.X, a.Y);
        var end = (a.X + dx * far, a.Y + dy * far);
        Line(svg, view.X(start.Item1), view.Y(start.Item2), view.X(end.Item1), view.Y(end.Item2), color);
    }

    private static void Line(StringBuilder svg, double x1, double y1, double x2, double y2, int color) =>
        svg.Append($"<line class=\"geo-line s{color}\" x1=\"{N(x1)}\" y1=\"{N(y1)}\" x2=\"{N(x2)}\" y2=\"{N(y2)}\"/>");

    /// <summary>The name of a segment, line or ray: beside the middle of its two points, away from the drawing.</summary>
    private static void WriteFigureLabel(StringBuilder svg, GeometryFigure figure, View view, (double X, double Y) centroid)
    {
        var (a, b) = (figure.Points[0], figure.Points[1]);
        var (ax, ay, bx, by) = (view.X(a.X), view.Y(a.Y), view.X(b.X), view.Y(b.Y));
        var (mx, my) = ((ax + bx) / 2, (ay + by) / 2);
        var length = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
        var (nx, ny) = (-(by - ay) / length, (bx - ax) / length);

        // The side of the segment away from the middle of the drawing
        if (nx * (mx - centroid.X) + ny * (my - centroid.Y) < 0)
        {
            (nx, ny) = (-nx, -ny);
        }

        WriteText(svg, "geo-label", mx + nx * 12, my + ny * 12, nx, figure.Label!);
    }

    /// <summary>An arc at the vertex (filled lightly), or a small square when the angle is right.</summary>
    private static void WriteAngle(StringBuilder svg, GeometryAngle angle, View view)
    {
        var (bx, by) = (view.X(angle.Vertex.X), view.Y(angle.Vertex.Y));
        var (ux, uy, uLength) = Unit(view.X(angle.From.X) - bx, view.Y(angle.From.Y) - by);
        var (vx, vy, vLength) = Unit(view.X(angle.To.X) - bx, view.Y(angle.To.Y) - by);

        var cos = Math.Clamp(ux * vx + uy * vy, -1, 1);
        var degrees = Math.Acos(cos) * 180 / Math.PI;
        var radius = Math.Min(AngleRadius, 0.4 * Math.Min(uLength, vLength));

        if (Math.Abs(degrees - 90) < 0.5)
        {
            var side = radius * 0.6;
            svg.Append($"<path class=\"geo-angle\" d=\"M{N(bx + ux * side)},{N(by + uy * side)} L{N(bx + (ux + vx) * side)},{N(by + (uy + vy) * side)} L{N(bx + vx * side)},{N(by + vy * side)} L{N(bx)},{N(by)} Z\"/>");
        }
        else
        {
            // Sweep 1 turns clockwise on the screen (y grows downwards): the way from u to v when the cross product is positive
            var sweep = ux * vy - uy * vx > 0 ? 1 : 0;
            svg.Append($"<path class=\"geo-angle\" d=\"M{N(bx)},{N(by)} L{N(bx + ux * radius)},{N(by + uy * radius)} A{N(radius)},{N(radius)} 0 0 {sweep} {N(bx + vx * radius)},{N(by + vy * radius)} Z\"/>");
        }

        if (angle.Label != null)
        {
            // On the bisector, just outside the arc (a straight angle has none: the label goes to its side)
            var (dx, dy, length) = Unit(ux + vx, uy + vy);
            if (length < 1e-6)
            {
                (dx, dy) = (-uy, ux);
            }

            WriteText(svg, "geo-label", bx + dx * (radius + 11), by + dy * (radius + 11), dx, angle.Label);
        }
    }

    private static void WriteGrid(StringBuilder svg, View view)
    {
        var xStep = GraphSvgWriter.NiceStep(view.WorldWidth, 10);
        var yStep = GraphSvgWriter.NiceStep(view.WorldHeight, 8);
        var step = Math.Max(xStep, yStep);  // the same step on both axes keeps the squares square
        var xs = Ticks(view.XMin, view.XMax, step).ToList();
        var ys = Ticks(view.YMin, view.YMax, step).ToList();

        svg.Append("<g class=\"grid\">");
        foreach (var x in xs)
        {
            svg.Append($"<line x1=\"{N(view.X(x))}\" y1=\"{N(view.Top)}\" x2=\"{N(view.X(x))}\" y2=\"{N(view.Top + view.PlotHeight)}\"/>");
        }

        foreach (var y in ys)
        {
            svg.Append($"<line x1=\"{N(view.Left)}\" y1=\"{N(view.Y(y))}\" x2=\"{N(view.Left + view.PlotWidth)}\" y2=\"{N(view.Y(y))}\"/>");
        }

        svg.Append("</g><g class=\"axes\">");
        if (view.YMin <= 0 && view.YMax >= 0)
        {
            svg.Append($"<line x1=\"{N(view.Left)}\" y1=\"{N(view.Y(0))}\" x2=\"{N(view.Left + view.PlotWidth)}\" y2=\"{N(view.Y(0))}\"/>");
        }

        if (view.XMin <= 0 && view.XMax >= 0)
        {
            svg.Append($"<line x1=\"{N(view.X(0))}\" y1=\"{N(view.Top)}\" x2=\"{N(view.X(0))}\" y2=\"{N(view.Top + view.PlotHeight)}\"/>");
        }

        svg.Append($"<rect class=\"frame\" x=\"{N(view.Left)}\" y=\"{N(view.Top)}\" width=\"{N(view.PlotWidth)}\" height=\"{N(view.PlotHeight)}\"/>");
        svg.Append("</g><g class=\"ticks\">");
        foreach (var x in xs)
        {
            svg.Append($"<text x=\"{N(view.X(x))}\" y=\"{N(view.Top + view.PlotHeight + 18)}\" text-anchor=\"middle\">").Append(GraphSvgWriter.Label(x, step)).Append("</text>");
        }

        foreach (var y in ys)
        {
            svg.Append($"<text x=\"{N(view.Left - 6)}\" y=\"{N(view.Y(y) + 4)}\" text-anchor=\"end\">").Append(GraphSvgWriter.Label(y, step)).Append("</text>");
        }

        svg.Append("</g>");
    }

    private static IEnumerable<double> Ticks(double min, double max, double step)
    {
        var first = Math.Ceiling(min / step) * step;
        for (var i = 0; i < 100; i++)
        {
            var value = first + i * step;
            if (value > max + step * 1e-9)
            {
                yield break;
            }

            yield return Math.Round(value / step) * step;
        }
    }

    /// <summary>A text whose anchor follows the direction it was pushed in, so it never covers its point.</summary>
    private static void WriteText(StringBuilder svg, string cssClass, double x, double y, double direction, string text)
    {
        var anchor = direction > 0.35 ? "start" : direction < -0.35 ? "end" : "middle";
        svg.Append($"<text class=\"{cssClass}\" x=\"{N(x)}\" y=\"{N(y)}\" text-anchor=\"{anchor}\" dominant-baseline=\"middle\">")
            .Append(Encode(text)).Append("</text>");
    }

    /// <summary>The middle of the points on the screen: names are pushed away from it.</summary>
    private static (double X, double Y) Centroid(GeometrySpec spec, View view) =>
        (spec.Points.Average(p => view.X(p.X)), spec.Points.Average(p => view.Y(p.Y)));

    private static (double X, double Y) Away(double x, double y, (double X, double Y) from, (double X, double Y) fallback)
    {
        var (dx, dy, length) = Unit(x - from.X, y - from.Y);
        if (length < 1e-6)
        {
            var (fx, fy, _) = Unit(fallback.X, fallback.Y);
            return (fx, fy);
        }

        return (dx, dy);
    }

    private static (double X, double Y, double Length) Unit(double x, double y)
    {
        var length = Math.Sqrt(x * x + y * y);
        return length < 1e-12 ? (0, 0, 0) : (x / length, y / length, length);
    }

    private static string Points(IEnumerable<GeometryPoint> points, View view) =>
        string.Join(' ', points.Select(p => N(view.X(p.X)) + "," + N(view.Y(p.Y))));

    private static string Describe(GeometrySpec spec)
    {
        var parts = new List<string>();
        foreach (var figure in spec.Figures)
        {
            var names = string.Concat(figure.Points.Select(p => p.Name));
            parts.Add(figure.Kind switch
            {
                GeometryLineKind.Segment => "отсечка " + names,
                GeometryLineKind.Line => "права " + names,
                GeometryLineKind.Ray => "лъч " + names,
                _ => (figure.Points.Count == 3 ? "триъгълник " : figure.Points.Count == 4 ? "четириъгълник " : "многоъгълник ") + names,
            });
        }

        parts.AddRange(spec.Circles.Select(c => c.Description));
        parts.AddRange(spec.Angles.Select(a => "ъгъл " + a.Name));
        if (parts.Count == 0)
        {
            parts.Add("точки " + string.Join(", ", spec.Points.Select(p => p.Name)));
        }

        return "Чертеж: " + string.Join("; ", parts);
    }

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Encode(string text) => WebUtility.HtmlEncode(text);

    /// <summary>
    /// The part of the plane in view and its place on the screen: the points and circles with some room,
    /// one scale for both axes, at most <see cref="MaxWidth"/> × <see cref="MaxHeight"/> pixels.
    /// </summary>
    private sealed class View
    {
        public double XMin { get; private init; }
        public double XMax { get; private init; }
        public double YMin { get; private init; }
        public double YMax { get; private init; }
        public double Scale { get; private init; }
        public double Left { get; private init; }
        public double Top { get; private init; }
        public double PlotWidth { get; private init; }
        public double PlotHeight { get; private init; }
        public double Width { get; private init; }
        public double Height { get; private init; }
        public double WorldWidth => XMax - XMin;
        public double WorldHeight => YMax - YMin;

        public static View Fit(GeometrySpec spec)
        {
            var xs = spec.Points.Select(p => p.X)
                .Concat(spec.Circles.SelectMany(c => new[] { c.Center.X - c.Radius, c.Center.X + c.Radius }))
                .ToList();
            var ys = spec.Points.Select(p => p.Y)
                .Concat(spec.Circles.SelectMany(c => new[] { c.Center.Y - c.Radius, c.Center.Y + c.Radius }))
                .ToList();

            if (spec.Axes)
            {
                // The origin is in view, so the axes show
                xs.Add(0);
                ys.Add(0);
            }

            var (xMin, xMax, yMin, yMax) = (xs.Min(), xs.Max(), ys.Min(), ys.Max());
            var size = Math.Max(Math.Max(xMax - xMin, yMax - yMin), 1e-6);
            var pad = spec.Axes ? size * 0.08 : size * 0.04;
            if (xMax - xMin < size * 0.2)
            {
                // A drawing on one vertical line still gets some width
                (xMin, xMax) = ((xMin + xMax) / 2 - size * 0.1, (xMin + xMax) / 2 + size * 0.1);
            }

            if (yMax - yMin < size * 0.2)
            {
                (yMin, yMax) = ((yMin + yMax) / 2 - size * 0.1, (yMin + yMax) / 2 + size * 0.1);
            }

            (xMin, xMax, yMin, yMax) = (xMin - pad, xMax + pad, yMin - pad, yMax + pad);

            var (left, bottom) = spec.Axes ? (AxisMargin, AxisMargin - 14) : (Margin, Margin);
            var scale = Math.Min((MaxWidth - left - Margin) / (xMax - xMin), (MaxHeight - Margin - bottom) / (yMax - yMin));
            var (plotWidth, plotHeight) = ((xMax - xMin) * scale, (yMax - yMin) * scale);

            return new View
            {
                XMin = xMin,
                XMax = xMax,
                YMin = yMin,
                YMax = yMax,
                Scale = scale,
                Left = left,
                Top = Margin,
                PlotWidth = plotWidth,
                PlotHeight = plotHeight,
                Width = left + plotWidth + Margin,
                Height = Margin + plotHeight + bottom,
            };
        }

        public double X(double x) => Left + (x - XMin) * Scale;

        public double Y(double y) => Top + (YMax - y) * Scale;
    }
}
