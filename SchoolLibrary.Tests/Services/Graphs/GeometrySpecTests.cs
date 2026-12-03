using SchoolLibrary.Services.Markdown.Graphs;

namespace SchoolLibrary.Tests.Services.Graphs;

public class GeometrySpecTests
{
    [Fact]
    public void Parse_ReadsEveryKindOfLine()
    {
        var spec = GeometrySpec.Parse("""
            заглавие: Триъгълник
            # коментар
            A = (0; 0)
            B(6; 0)
            точка: C = (2,5; 4)
            H = (2.5, 0)
            O = (3; 1)
            триъгълник: ABC
            отсечка: CH h
            права: AB
            лъч: A C
            многоъгълник: A, B, C, H
            окръжност: O 2
            окръжност: O A
            ъгъл: BAC α
            оси: да
            """);

        Assert.Equal("Триъгълник", spec.Title);
        Assert.True(spec.Axes);
        Assert.Equal(new[] { "A", "B", "C", "H", "O" }, spec.Points.Select(p => p.Name));
        Assert.Equal(new GeometryPoint("C", 2.5, 4), spec.Points[2]);
        Assert.Equal(
            new[] { GeometryLineKind.Polygon, GeometryLineKind.Segment, GeometryLineKind.Line, GeometryLineKind.Ray, GeometryLineKind.Polygon },
            spec.Figures.Select(f => f.Kind));
        Assert.Equal("h", spec.Figures[1].Label);
        Assert.Equal(new[] { "A", "C" }, spec.Figures[3].Points.Select(p => p.Name));
        Assert.Equal(4, spec.Figures[4].Points.Count);
        Assert.Equal(2, spec.Circles[0].Radius);
        Assert.Equal(Math.Sqrt(10), spec.Circles[1].Radius, 9);
        Assert.Equal("BAC", spec.Angles[0].Name);
        Assert.Equal("α", spec.Angles[0].Label);
    }

    [Fact]
    public void Parse_EnglishKeywords_Work()
    {
        var spec = GeometrySpec.Parse("""
            title: Square
            A = (0; 0)
            B = (1; 0)
            C = (1; 1)
            D = (0; 1)
            polygon: ABCD
            segment: AC
            circle: A 1
            angle: DAB
            axes: no
            """);

        Assert.Equal("Square", spec.Title);
        Assert.False(spec.Axes);
        Assert.Equal(2, spec.Figures.Count);
        Assert.Single(spec.Circles);
        Assert.Single(spec.Angles);
    }

    [Fact]
    public void Parse_PointNames_WithDigitsAndPrimes()
    {
        var spec = GeometrySpec.Parse("""
            A1 = (0; 0)
            A' = (1; 0)
            B_2 = (0; 1)
            триъгълник: A1A'B_2
            """);

        Assert.Equal(new[] { "A1", "A'", "B_2" }, spec.Figures[0].Points.Select(p => p.Name));
    }

    [Fact]
    public void Parse_LabelStartingWithACapital_IsNotTakenForAPoint()
    {
        var spec = GeometrySpec.Parse("A = (0; 0)\nB = (1; 0)\nотсечка: AB Base");

        Assert.Equal("Base", spec.Figures[0].Label);
        Assert.Equal(2, spec.Figures[0].Points.Count);
    }

    [Fact]
    public void Parse_AxesAreOffByDefault()
    {
        var spec = GeometrySpec.Parse("A = (1; 1)");

        Assert.False(spec.Axes);
        Assert.Null(spec.Title);
    }

    [Theory]
    [InlineData("", "няма какво да се начертае")]
    [InlineData("отсечка: AB", "точката A не е зададена")]
    [InlineData("A = (0; 0)\nA = (1; 1)", "вече е зададена")]
    [InlineData("A = (0; 0)\nB = (0; 0)\nотсечка: AB", "съвпадат")]
    [InlineData("A = (0; 0)\nB = (1; 0)\nтриъгълник: AB", "три точки")]
    [InlineData("A = (0; 0)\nB = (1; 0)\nC = (1; 1)\nтриъгълник: ABA", "два пъти")]
    [InlineData("A = (0; 0)\nB = (1; 0)\nъгъл: AB", "три точки")]
    [InlineData("A = (0; 0)\nB = (1; 0)\nъгъл: ABB", "с дължина 0")]
    [InlineData("A = (0; 0)\nокръжност: A", "липсва радиусът")]
    [InlineData("A = (0; 0)\nокръжност: A -1", "по-голям от 0")]
    [InlineData("A = (0; 0)\nокръжност: A A", "по-голям от 0")]
    [InlineData("A = (0; 0)\nоси: може би", "оси: да")]
    [InlineData("A = (0; 0)\nквадрат: A", "не е познат вид")]
    [InlineData("y = x^2", "не е разпознат")]
    [InlineData("A = (1; 2; 3)", "A = (2; 3)")]
    [InlineData("A = (x; 2)", "не е число")]
    [InlineData("A = (2000000; 0)", "числата трябва да са между")]
    public void Parse_InvalidInput_Throws(string source, string reason)
    {
        var error = Assert.Throws<GraphException>(() => GeometrySpec.Parse(source));

        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void Parse_Error_NamesTheLine()
    {
        var error = Assert.Throws<GraphException>(() => GeometrySpec.Parse("A = (0; 0)\n\nотсечка: AZ"));

        Assert.StartsWith("ред 3:", error.Message);
    }

    [Fact]
    public void Parse_Limits_AreEnforced()
    {
        var tooLong = string.Join("\n", Enumerable.Repeat("# ред", GeometrySpec.MaxLines + 1));
        Assert.Contains("по-дълъг", Assert.Throws<GraphException>(() => GeometrySpec.Parse(tooLong)).Message);

        var tooManyPoints = string.Join("\n", Enumerable.Range(0, GeometrySpec.MaxPoints + 1)
            .Select(i => $"{(char)('A' + i % 26)}{i / 26 + 1} = ({i}; 0)"));
        Assert.Contains("най-много 30 точки", Assert.Throws<GraphException>(() => GeometrySpec.Parse(tooManyPoints)).Message);

        var tooManyShapes = "A = (0; 0)\nB = (1; 0)\n"
            + string.Join("\n", Enumerable.Repeat("отсечка: AB", GeometrySpec.MaxShapes + 1));
        Assert.Contains("най-много 30 фигури", Assert.Throws<GraphException>(() => GeometrySpec.Parse(tooManyShapes)).Message);

        var bigPolygon = string.Join("\n", Enumerable.Range(0, 13).Select(i => $"{(char)('A' + i)} = ({i}; {i % 2})"))
            + "\nмногоъгълник: ABCDEFGHIJKLM";
        Assert.Contains("3 до 12", Assert.Throws<GraphException>(() => GeometrySpec.Parse(bigPolygon)).Message);
    }

    [Fact]
    public void Parse_LongTitleAndLabel_AreCut()
    {
        var spec = GeometrySpec.Parse($"заглавие: {new string('а', 150)}\nA = (0; 0)\nB = (1; 0)\nотсечка: AB {new string('б', 40)}");

        Assert.Equal(100, spec.Title!.Length);
        Assert.Equal(20, spec.Figures[0].Label!.Length);
    }
}
