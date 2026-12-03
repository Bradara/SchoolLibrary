using System.Globalization;
using System.Text.RegularExpressions;

namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>A curve y = f(x) with the label shown in the legend ("f(x) = x^2").</summary>
public sealed record GraphFunction(string Label, MathExpression Expression);

/// <summary>A labelled point.</summary>
public sealed record GraphPoint(double X, double Y, string? Label);

/// <summary>
/// What a ```graph block asks for, one item per line:
/// <code>
/// заглавие: Парабола и права     (or title:)
/// y = x^2 - 4                    a function; "f(x) = …" names it
/// x = 3                          a vertical line
/// точка: (2; 0) A                (or point:) a point with an optional label
/// x: -5..5                       the x range (default −10..10)
/// y: -5..10                      the y range (default: fitted to the curves)
/// </code>
/// Empty lines and lines starting with # are ignored. Throws <see cref="GraphException"/> with the
/// line number and a reason in Bulgarian.
/// </summary>
public sealed class GraphSpec
{
    public const int MaxLines = 40;
    public const int MaxCurves = 6;
    public const int MaxPoints = 20;
    public const double MaxCoordinate = 1_000_000;
    private const int MaxTitleLength = 100;
    private const int MaxLabelLength = 20;

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex Setting = new(
        @"^(?<key>заглавие|title|точка|point|x|y)\s*:\s*(?<value>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex Function = new(
        @"^(?:y|(?<name>[a-zA-Z][a-zA-Z0-9_]{0,9})\s*\(\s*x\s*\))\s*=\s*(?<formula>.+)$",
        RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex VerticalLine = new(
        @"^x\s*=\s*(?<value>[^xX=]+)$", RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex Range = new(
        @"^(?<from>.+?)\s*(?:\.\.\.?|…)\s*(?<to>.+)$",
        RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex Point = new(
        @"^\((?<inner>.*)\)\s*(?<label>[^()]*)$",
        RegexOptions.CultureInvariant, Timeout);

    public string? Title { get; private set; }

    public List<GraphFunction> Functions { get; } = new();

    public List<double> VerticalLines { get; } = new();

    public List<GraphPoint> Points { get; } = new();

    public double XMin { get; private set; } = -10;

    public double XMax { get; private set; } = 10;

    /// <summary>The y range asked for, or null to fit it to the curves.</summary>
    public (double Min, double Max)? YRange { get; private set; }

    public static GraphSpec Parse(string source)
    {
        var spec = new GraphSpec();
        var lines = (source ?? string.Empty).Replace("\r\n", "\n").Split('\n');

        if (lines.Length > MaxLines)
        {
            throw new GraphException($"блокът е по-дълъг от {MaxLines} реда.");
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            try
            {
                spec.ReadLine(line);
            }
            catch (GraphException e)
            {
                throw new GraphException($"ред {i + 1}: {e.Message}");
            }
        }

        if (spec.Functions.Count == 0 && spec.VerticalLines.Count == 0 && spec.Points.Count == 0)
        {
            throw new GraphException("няма какво да се начертае — добавете ред като „y = x^2“.");
        }

        return spec;
    }

    private void ReadLine(string line)
    {
        // "x = 3" is a vertical line, "x: -5..5" a range; both start with x, so the line is checked first
        var vertical = VerticalLine.Match(line);
        if (vertical.Success)
        {
            AddCurveSlot();
            VerticalLines.Add(ReadNumber(vertical.Groups["value"].Value));
            return;
        }

        var setting = Setting.Match(line);
        if (setting.Success)
        {
            var value = setting.Groups["value"].Value.Trim();
            switch (setting.Groups["key"].Value.ToLowerInvariant())
            {
                case "заглавие":
                case "title":
                    Title = value.Length > MaxTitleLength ? value[..MaxTitleLength] : value;
                    return;
                case "точка":
                case "point":
                    AddPoint(value);
                    return;
                case "x":
                    (XMin, XMax) = ReadRange(value);
                    return;
                default:
                    YRange = ReadRange(value);
                    return;
            }
        }

        var function = Function.Match(line);
        if (function.Success)
        {
            AddCurveSlot();
            var name = function.Groups["name"].Success ? function.Groups["name"].Value + "(x)" : "y";
            var formula = function.Groups["formula"].Value.Trim();
            Functions.Add(new GraphFunction($"{name} = {formula}", MathExpression.Parse(formula)));
            return;
        }

        throw new GraphException("не е разпознат. Очаква се например „y = 2x + 1“, „x: -5..5“ или „точка: (1; 2) A“.");
    }

    private void AddCurveSlot()
    {
        if (Functions.Count + VerticalLines.Count >= MaxCurves)
        {
            throw new GraphException($"една графика може да има най-много {MaxCurves} линии.");
        }
    }

    private void AddPoint(string value)
    {
        if (Points.Count >= MaxPoints)
        {
            throw new GraphException($"една графика може да има най-много {MaxPoints} точки.");
        }

        var match = Point.Match(value);
        if (!match.Success)
        {
            throw new GraphException("точката се записва като „(2; 3) A“.");
        }

        var label = match.Groups["label"].Value.Trim();
        if (label.Length > MaxLabelLength)
        {
            label = label[..MaxLabelLength];
        }

        // "(2; 3)", or "(2, 3)" when there is no semicolon ("(2,5; 3)" has a decimal comma)
        var inner = match.Groups["inner"].Value;
        var parts = inner.Split(inner.Contains(';') ? ';' : ',');
        if (parts.Length != 2)
        {
            throw new GraphException("точката се записва като „(2; 3) A“.");
        }

        Points.Add(new GraphPoint(ReadNumber(parts[0]), ReadNumber(parts[1]), label.Length == 0 ? null : label));
    }

    private static (double, double) ReadRange(string value)
    {
        var match = Range.Match(value);
        if (!match.Success)
        {
            throw new GraphException("интервалът се записва като „-5..5“.");
        }

        var from = ReadNumber(match.Groups["from"].Value);
        var to = ReadNumber(match.Groups["to"].Value);

        if (from >= to)
        {
            throw new GraphException("началото на интервала трябва да е по-малко от края.");
        }

        return (from, to);
    }

    /// <summary>
    /// A number: "-2", "2,5", "−0.5", or a value without x such as "2pi", "pi/2", "√2" (handy for
    /// trigonometry: "x: -2pi..2pi").
    /// </summary>
    internal static double ReadNumber(string text)
    {
        var normalized = text.Replace(" ", string.Empty).Replace('−', '-').Replace(',', '.');

        if (!double.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value))
        {
            value = ReadConstant(text);
        }

        if (Math.Abs(value) > MaxCoordinate)
        {
            throw new GraphException($"числата трябва да са между −{MaxCoordinate:0} и {MaxCoordinate:0}.");
        }

        return value;
    }

    private static double ReadConstant(string text)
    {
        if (text.Contains('x') || text.Contains('X'))
        {
            throw new GraphException($"„{text.Trim()}“ не е число.");
        }

        try
        {
            var value = MathExpression.Parse(text).Evaluate(0);
            if (double.IsFinite(value))
            {
                return value;
            }
        }
        catch (GraphException)
        {
            // reported below with the text that was written
        }

        throw new GraphException($"„{text.Trim()}“ не е число.");
    }
}
