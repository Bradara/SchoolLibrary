using System.Text.RegularExpressions;

namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>A named point of a drawing.</summary>
public sealed record GeometryPoint(string Name, double X, double Y);

/// <summary>The kinds of straight figures through named points.</summary>
public enum GeometryLineKind
{
    Segment,
    Line,
    Ray,
    Polygon,
}

/// <summary>A segment, a line, a ray (from the first point through the second) or a polygon.</summary>
public sealed record GeometryFigure(GeometryLineKind Kind, IReadOnlyList<GeometryPoint> Points, string? Label);

/// <summary>A circle with its center and radius.</summary>
public sealed record GeometryCircle(GeometryPoint Center, double Radius, string Description);

/// <summary>The angle at <see cref="Vertex"/> between the rays to <see cref="From"/> and <see cref="To"/>.</summary>
public sealed record GeometryAngle(GeometryPoint From, GeometryPoint Vertex, GeometryPoint To, string? Label)
{
    public string Name => From.Name + Vertex.Name + To.Name;
}

/// <summary>
/// What a ```geometry block asks for, one item per line:
/// <code>
/// заглавие: Триъгълник ABC      (or title:)
/// A = (0; 0)                    a named point (A, B1, A', A_1)
/// B = (6; 0)
/// триъгълник: ABC               (triangle:, многоъгълник:/polygon: with 3–12 points)
/// отсечка: CH h                 (segment:) with an optional label at its middle
/// права: AB                     (line:) through two points
/// лъч: AB                       (ray:) from A through B
/// окръжност: O 3                (circle:) center and radius, or "O A" (through the point A)
/// ъгъл: ABC α                   (angle:) the arc at B, a square for a right angle
/// оси: да                       (axes:) a grid with axes; no axes by default
/// </code>
/// Points are named before they are used. Empty lines and lines starting with # are ignored. Throws
/// <see cref="GraphException"/> with the line number and a reason in Bulgarian.
/// </summary>
public sealed class GeometrySpec
{
    public const int MaxLines = 60;
    public const int MaxPoints = 30;
    public const int MaxShapes = 30;
    public const int MaxPolygonPoints = 12;
    private const int MaxTitleLength = 100;
    private const int MaxLabelLength = 20;

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);

    private const string NamePattern = @"[A-Z](?:_?[0-9]{1,2})?'{0,2}";

    private static readonly Regex PointLine = new(
        @"^(?:(?:точка|point)\s*:\s*)?(?<name>" + NamePattern + @")\s*=?\s*\((?<inner>[^()]*)\)$",
        RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex Setting = new(
        @"^(?<key>[\p{L}]+)\s*:\s*(?<value>.*)$", RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex Name = new("^" + NamePattern, RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex NamesThenLabel = new(
        @"^(?<names>(?:" + NamePattern + @")(?:[\s,]*" + NamePattern + @")*)(?:\s+(?<label>.*))?$",
        RegexOptions.CultureInvariant, Timeout);

    private readonly Dictionary<string, GeometryPoint> _byName = new(StringComparer.Ordinal);

    public string? Title { get; private set; }

    public bool Axes { get; private set; }

    public List<GeometryPoint> Points { get; } = new();

    public List<GeometryFigure> Figures { get; } = new();

    public List<GeometryCircle> Circles { get; } = new();

    public List<GeometryAngle> Angles { get; } = new();

    private int ShapeCount => Figures.Count + Circles.Count + Angles.Count;

    public static GeometrySpec Parse(string source)
    {
        var spec = new GeometrySpec();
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

        if (spec.Points.Count == 0)
        {
            throw new GraphException("няма какво да се начертае — добавете точки като „A = (0; 0)“.");
        }

        return spec;
    }

    private void ReadLine(string line)
    {
        var point = PointLine.Match(line);
        if (point.Success)
        {
            AddPoint(point.Groups["name"].Value, point.Groups["inner"].Value);
            return;
        }

        var setting = Setting.Match(line);
        if (!setting.Success)
        {
            throw new GraphException("не е разпознат. Очаква се например „A = (0; 0)“, „отсечка: AB“ или „ъгъл: ABC“.");
        }

        var value = setting.Groups["value"].Value.Trim();
        switch (setting.Groups["key"].Value.ToLowerInvariant())
        {
            case "заглавие":
            case "title":
                Title = value.Length > MaxTitleLength ? value[..MaxTitleLength] : value;
                return;
            case "оси":
            case "axes":
                Axes = ReadYesNo(value);
                return;
            case "отсечка":
            case "segment":
                AddFigure(GeometryLineKind.Segment, value, 2, 2, "отсечката се записва като „AB“.");
                return;
            case "права":
            case "line":
                AddFigure(GeometryLineKind.Line, value, 2, 2, "правата се записва с две точки: „AB“.");
                return;
            case "лъч":
            case "ray":
                AddFigure(GeometryLineKind.Ray, value, 2, 2, "лъчът се записва с началото и още една точка: „AB“.");
                return;
            case "триъгълник":
            case "triangle":
                AddFigure(GeometryLineKind.Polygon, value, 3, 3, "триъгълникът се записва с три точки: „ABC“.");
                return;
            case "четириъгълник":
            case "quadrilateral":
                AddFigure(GeometryLineKind.Polygon, value, 4, 4, "четириъгълникът се записва с четири точки: „ABCD“.");
                return;
            case "многоъгълник":
            case "polygon":
                AddFigure(GeometryLineKind.Polygon, value, 3, MaxPolygonPoints,
                    $"многоъгълникът се записва с 3 до {MaxPolygonPoints} точки: „ABCDE“.");
                return;
            case "окръжност":
            case "circle":
                AddCircle(value);
                return;
            case "ъгъл":
            case "angle":
                AddAngle(value);
                return;
            default:
                throw new GraphException($"„{setting.Groups["key"].Value}“ не е познат вид. Може: отсечка, права, лъч, триъгълник, многоъгълник, окръжност, ъгъл, оси.");
        }
    }

    private void AddPoint(string name, string inner)
    {
        if (_byName.ContainsKey(name))
        {
            throw new GraphException($"точката {name} вече е зададена.");
        }

        if (Points.Count >= MaxPoints)
        {
            throw new GraphException($"един чертеж може да има най-много {MaxPoints} точки.");
        }

        // "(2; 3)", or "(2, 3)" when there is no semicolon ("(2,5; 3)" has a decimal comma)
        var parts = inner.Split(inner.Contains(';') ? ';' : ',');
        if (parts.Length != 2)
        {
            throw new GraphException("точката се записва като „A = (2; 3)“.");
        }

        var point = new GeometryPoint(name, GraphSpec.ReadNumber(parts[0]), GraphSpec.ReadNumber(parts[1]));
        Points.Add(point);
        _byName[name] = point;
    }

    private void AddFigure(GeometryLineKind kind, string value, int min, int max, string format)
    {
        var (points, label) = ReadNamesAndLabel(value, format);
        if (points.Count < min || points.Count > max)
        {
            throw new GraphException(format);
        }

        if (points.Select(p => p.Name).Distinct().Count() != points.Count)
        {
            throw new GraphException("една и съща точка е записана два пъти.");
        }

        if (kind != GeometryLineKind.Polygon && SamePlace(points[0], points[1]))
        {
            throw new GraphException($"точките {points[0].Name} и {points[1].Name} съвпадат.");
        }

        CountShape();
        Figures.Add(new GeometryFigure(kind, points, kind == GeometryLineKind.Polygon ? null : label));
    }

    private void AddCircle(string value)
    {
        var center = Name.Match(value);
        if (!center.Success)
        {
            throw new GraphException("окръжността се записва като „O 3“ (център и радиус) или „O A“ (през точката A).");
        }

        var centerPoint = Find(center.Value);
        var rest = value[center.Length..].Trim().TrimStart(';', ',').Trim();
        if (rest.Length == 0)
        {
            throw new GraphException("липсва радиусът: „окръжност: O 3“ или „окръжност: O A“.");
        }

        double radius;
        string description;
        if (Name.Match(rest) is { Success: true } through && through.Length == rest.Length)
        {
            var throughPoint = Find(through.Value);
            radius = Distance(centerPoint, throughPoint);
            description = $"окръжност с център {centerPoint.Name} през {throughPoint.Name}";
        }
        else
        {
            radius = GraphSpec.ReadNumber(rest);
            description = $"окръжност с център {centerPoint.Name} и радиус {GraphSvgWriter.Label(radius, 0.001)}";
        }

        if (!(radius > 0))
        {
            throw new GraphException("радиусът трябва да е по-голям от 0.");
        }

        CountShape();
        Circles.Add(new GeometryCircle(centerPoint, radius, description));
    }

    private void AddAngle(string value)
    {
        const string format = "ъгълът се записва с три точки, върхът е в средата: „ABC“ (и по желание име: „ABC α“).";
        var (points, label) = ReadNamesAndLabel(value, format);
        if (points.Count != 3)
        {
            throw new GraphException(format);
        }

        if (SamePlace(points[0], points[1]) || SamePlace(points[2], points[1]))
        {
            throw new GraphException($"рамото на ъгъла {points[0].Name}{points[1].Name}{points[2].Name} е с дължина 0.");
        }

        CountShape();
        Angles.Add(new GeometryAngle(points[0], points[1], points[2], label));
    }

    /// <summary>"ABC", "A B C" or "A, B, C", then an optional label after a space.</summary>
    private (List<GeometryPoint> Points, string? Label) ReadNamesAndLabel(string value, string format)
    {
        var match = NamesThenLabel.Match(value);
        if (!match.Success)
        {
            throw new GraphException(format);
        }

        var names = new List<GeometryPoint>();
        var text = match.Groups["names"].Value;
        var position = 0;
        while (position < text.Length)
        {
            if (text[position] is ' ' or ',' or '\t')
            {
                position++;
                continue;
            }

            var name = Name.Match(text[position..]);
            names.Add(Find(name.Value));
            position += name.Length;
        }

        var label = match.Groups["label"].Success ? match.Groups["label"].Value.Trim() : string.Empty;
        if (label.Length > MaxLabelLength)
        {
            label = label[..MaxLabelLength];
        }

        return (names, label.Length == 0 ? null : label);
    }

    private GeometryPoint Find(string name) =>
        _byName.TryGetValue(name, out var point)
            ? point
            : throw new GraphException($"точката {name} не е зададена (запишете първо „{name} = (x; y)“).");

    private void CountShape()
    {
        if (ShapeCount >= MaxShapes)
        {
            throw new GraphException($"един чертеж може да има най-много {MaxShapes} фигури.");
        }
    }

    private static bool ReadYesNo(string value) => value.ToLowerInvariant() switch
    {
        "да" or "yes" or "true" => true,
        "не" or "no" or "false" => false,
        _ => throw new GraphException("пише се „оси: да“ или „оси: не“."),
    };

    private static bool SamePlace(GeometryPoint a, GeometryPoint b) => Distance(a, b) < 1e-9;

    public static double Distance(GeometryPoint a, GeometryPoint b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
