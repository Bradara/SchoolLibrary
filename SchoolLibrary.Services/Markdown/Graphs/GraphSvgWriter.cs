using System.Globalization;
using System.Net;
using System.Text;

namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>
/// Draws a <see cref="GraphSpec"/> as an inline SVG figure: grid, axes through 0, numbered ticks on the
/// left and bottom edges, the curves (broken where the function has no value or jumps over an
/// asymptote, as tan or 1/x do), vertical lines, points and a legend. Every number is written by this
/// class and every text is HTML-encoded; the colors come from CSS classes, so the figure follows the
/// site's theme.
/// </summary>
public static class GraphSvgWriter
{
    private const double Width = 600;
    private const double Height = 400;
    private const double Left = 48;
    private const double Right = 16;
    private const double Top = 12;
    private const double Bottom = 30;
    private const int Samples = 600;

    public static string Write(GraphSpec spec, int index)
    {
        var (yMin, yMax) = spec.YRange ?? FitY(spec);
        var plot = new Plot(spec.XMin, spec.XMax, yMin, yMax);
        var clipId = $"sl-graph-{index}-clip";

        var svg = new StringBuilder();
        svg.Append("<figure class=\"sl-graph\">");

        if (!string.IsNullOrWhiteSpace(spec.Title))
        {
            svg.Append("<figcaption class=\"sl-graph-title\">").Append(Encode(spec.Title)).Append("</figcaption>");
        }

        svg.Append($"<svg class=\"sl-graph-svg\" viewBox=\"0 0 {N(Width)} {N(Height)}\" role=\"img\" aria-label=\"")
            .Append(Encode(Describe(spec))).Append("\">");
        svg.Append($"<defs><clipPath id=\"{clipId}\"><rect x=\"{N(Left)}\" y=\"{N(Top)}\" width=\"{N(plot.Width)}\" height=\"{N(plot.Height)}\"/></clipPath></defs>");

        WriteGrid(svg, plot);

        svg.Append($"<g clip-path=\"url(#{clipId})\">");
        var series = 0;
        foreach (var function in spec.Functions)
        {
            svg.Append($"<path class=\"curve s{++series}\" d=\"").Append(CurvePath(function.Expression, plot)).Append("\"/>");
        }

        foreach (var x in spec.VerticalLines)
        {
            var px = plot.X(x);
            svg.Append($"<line class=\"curve s{++series}\" x1=\"{N(px)}\" y1=\"{N(Top)}\" x2=\"{N(px)}\" y2=\"{N(Top + plot.Height)}\"/>");
        }

        svg.Append("</g>");

        foreach (var point in spec.Points.Where(p => plot.Contains(p.X, p.Y)))
        {
            var (px, py) = (plot.X(point.X), plot.Y(point.Y));
            svg.Append($"<circle class=\"point\" cx=\"{N(px)}\" cy=\"{N(py)}\" r=\"4\"/>");
            if (point.Label != null)
            {
                svg.Append($"<text class=\"point-label\" x=\"{N(px + 7)}\" y=\"{N(py - 7)}\">").Append(Encode(point.Label)).Append("</text>");
            }
        }

        svg.Append("</svg>");
        WriteLegend(svg, spec);
        svg.Append("</figure>");
        return svg.ToString();
    }

    /// <summary>The error box shown instead of a graph that cannot be drawn.</summary>
    public static string WriteError(string source, string reason) =>
        "<div class=\"sl-graph-error\"><p class=\"sl-graph-message\">Графиката не може да се начертае: "
        + Encode(reason) + "</p><pre>" + Encode(source) + "</pre></div>";

    private static void WriteGrid(StringBuilder svg, Plot plot)
    {
        var xStep = NiceStep(plot.XMax - plot.XMin, 10);
        var yStep = NiceStep(plot.YMax - plot.YMin, 8);

        svg.Append("<g class=\"grid\">");
        foreach (var x in Ticks(plot.XMin, plot.XMax, xStep))
        {
            svg.Append($"<line x1=\"{N(plot.X(x))}\" y1=\"{N(Top)}\" x2=\"{N(plot.X(x))}\" y2=\"{N(Top + plot.Height)}\"/>");
        }

        foreach (var y in Ticks(plot.YMin, plot.YMax, yStep))
        {
            svg.Append($"<line x1=\"{N(Left)}\" y1=\"{N(plot.Y(y))}\" x2=\"{N(Left + plot.Width)}\" y2=\"{N(plot.Y(y))}\"/>");
        }

        svg.Append("</g>");

        // The axes go through 0 when it is in view
        svg.Append("<g class=\"axes\">");
        if (plot.YMin <= 0 && plot.YMax >= 0)
        {
            svg.Append($"<line x1=\"{N(Left)}\" y1=\"{N(plot.Y(0))}\" x2=\"{N(Left + plot.Width)}\" y2=\"{N(plot.Y(0))}\"/>");
        }

        if (plot.XMin <= 0 && plot.XMax >= 0)
        {
            svg.Append($"<line x1=\"{N(plot.X(0))}\" y1=\"{N(Top)}\" x2=\"{N(plot.X(0))}\" y2=\"{N(Top + plot.Height)}\"/>");
        }

        svg.Append($"<rect class=\"frame\" x=\"{N(Left)}\" y=\"{N(Top)}\" width=\"{N(plot.Width)}\" height=\"{N(plot.Height)}\"/>");
        svg.Append("</g>");

        // Numbers on the edges, never over the curves
        svg.Append("<g class=\"ticks\">");
        foreach (var x in Ticks(plot.XMin, plot.XMax, xStep))
        {
            svg.Append($"<text x=\"{N(plot.X(x))}\" y=\"{N(Height - 10)}\" text-anchor=\"middle\">").Append(Label(x, xStep)).Append("</text>");
        }

        foreach (var y in Ticks(plot.YMin, plot.YMax, yStep))
        {
            svg.Append($"<text x=\"{N(Left - 6)}\" y=\"{N(plot.Y(y) + 4)}\" text-anchor=\"end\">").Append(Label(y, yStep)).Append("</text>");
        }

        svg.Append("</g>");
    }

    private static void WriteLegend(StringBuilder svg, GraphSpec spec)
    {
        var entries = spec.Functions.Select(f => f.Label)
            .Concat(spec.VerticalLines.Select(x => "x = " + Label(x, 0.001)))
            .ToList();

        if (entries.Count == 0)
        {
            return;
        }

        svg.Append("<ul class=\"sl-graph-legend\">");
        for (var i = 0; i < entries.Count; i++)
        {
            svg.Append($"<li class=\"s{i + 1}\"><span class=\"swatch\" aria-hidden=\"true\"></span>")
                .Append(Encode(entries[i])).Append("</li>");
        }

        svg.Append("</ul>");
    }

    /// <summary>
    /// The path of a curve. A piece ends where the function has no value, and where two neighbouring
    /// samples are out of view on opposite sides (an asymptote, not a steep part of the curve).
    /// Values far out of view are clamped, so the coordinates stay small; the clip path hides them.
    /// </summary>
    private static string CurvePath(MathExpression expression, Plot plot)
    {
        var path = new StringBuilder();
        var span = plot.YMax - plot.YMin;
        var (low, high) = (plot.YMin - span, plot.YMax + span);
        double? previous = null;

        for (var i = 0; i <= Samples; i++)
        {
            var x = plot.XMin + (plot.XMax - plot.XMin) * i / Samples;
            var y = expression.Evaluate(x);

            if (!double.IsFinite(y))
            {
                previous = null;
                continue;
            }

            var jumps = previous is { } p
                && ((p > plot.YMax && y < plot.YMin) || (p < plot.YMin && y > plot.YMax));

            path.Append(previous == null || jumps ? 'M' : 'L')
                .Append(N(plot.X(x))).Append(',').Append(N(plot.Y(Math.Clamp(y, low, high))));
            previous = y;
        }

        return path.ToString();
    }

    /// <summary>
    /// The y range when none is given: the values of the curves and the points, without the far ends
    /// of an asymptote, with a little room; 0 is included when it is close, so the x-axis shows.
    /// </summary>
    public static (double Min, double Max) FitY(GraphSpec spec)
    {
        var values = new List<double>();
        foreach (var function in spec.Functions)
        {
            for (var i = 0; i <= 200; i++)
            {
                var y = function.Expression.Evaluate(spec.XMin + (spec.XMax - spec.XMin) * i / 200);
                if (double.IsFinite(y))
                {
                    values.Add(y);
                }
            }
        }

        values.AddRange(spec.Points.Select(p => p.Y));

        if (values.Count == 0)
        {
            return (-10, 10);
        }

        values.Sort();
        var (low, high) = (values[0], values[^1]);
        var (p5, p95) = (values[(int)(values.Count * 0.05)], values[(int)Math.Min(values.Count - 1, values.Count * 0.95)]);

        if (p95 > p5 && high - low > 10 * (p95 - p5))
        {
            var room = (p95 - p5) * 0.25;
            (low, high) = (p5 - room, p95 + room);
        }

        if (low > 0 && low <= (high - low) * 0.5)
        {
            low = 0;
        }
        else if (high < 0 && -high <= (high - low) * 0.5)
        {
            high = 0;
        }

        if (high - low < 1e-9)
        {
            (low, high) = (low - 1, high + 1);
        }

        var pad = (high - low) * 0.05;
        return (Math.Max(low - pad, -GraphSpec.MaxCoordinate), Math.Min(high + pad, GraphSpec.MaxCoordinate));
    }

    /// <summary>A round step (1, 2 or 5 times a power of ten) giving about the wanted number of ticks.</summary>
    public static double NiceStep(double span, int wanted)
    {
        var raw = span / wanted;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var normalized = raw / magnitude;
        var nice = normalized < 1.5 ? 1 : normalized < 3 ? 2 : normalized < 7 ? 5 : 10;
        return nice * magnitude;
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

            // Rounded to the step, so 0.30000000000000004 is written as 0.3 and -0 as 0
            yield return Math.Round(value / step) * step;
        }
    }

    /// <summary>A tick number the Bulgarian way: decimal comma, a real minus sign.</summary>
    public static string Label(double value, double step)
    {
        var decimals = Math.Clamp((int)-Math.Floor(Math.Log10(step)), 0, 6);
        var rounded = Math.Round(value, decimals);
        if (rounded == 0)
        {
            rounded = 0;
        }

        var text = rounded.ToString("F" + decimals, CultureInfo.InvariantCulture);
        if (text.Contains('.'))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return text.Replace('.', ',').Replace("-", "−");
    }

    private static string Describe(GraphSpec spec)
    {
        var parts = spec.Functions.Select(f => f.Label)
            .Concat(spec.VerticalLines.Select(x => "x = " + Label(x, 0.001)))
            .Concat(spec.Points.Select(p => $"точка {p.Label} ({Label(p.X, 0.001)}; {Label(p.Y, 0.001)})".Replace("  ", " ")));
        return "Графика: " + string.Join("; ", parts);
    }

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Encode(string text) => WebUtility.HtmlEncode(text);

    /// <summary>Maps graph coordinates to SVG coordinates (y grows upwards in the graph, downwards in SVG).</summary>
    private sealed class Plot
    {
        public Plot(double xMin, double xMax, double yMin, double yMax)
        {
            (XMin, XMax, YMin, YMax) = (xMin, xMax, yMin, yMax);
        }

        public double XMin { get; }
        public double XMax { get; }
        public double YMin { get; }
        public double YMax { get; }
        public double Width => GraphSvgWriter.Width - Left - Right;
        public double Height => GraphSvgWriter.Height - Top - Bottom;

        public double X(double x) => Left + (x - XMin) / (XMax - XMin) * Width;

        public double Y(double y) => Top + (YMax - y) / (YMax - YMin) * Height;

        public bool Contains(double x, double y) => x >= XMin && x <= XMax && y >= YMin && y <= YMax;
    }
}
