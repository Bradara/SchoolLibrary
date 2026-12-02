using SchoolLibrary.Services.Markdown.Graphs;

namespace SchoolLibrary.Tests.Services.Graphs;

public class GraphSpecTests
{
    [Fact]
    public void Parse_ReadsEveryKindOfLine()
    {
        var spec = GraphSpec.Parse("""
            заглавие: Парабола и права
            # коментар
            y = x^2 - 4
            g(x) = 2x + 1
            x = 3
            точка: (2; 0) A
            point: (1,5; -2)
            x: -5..5
            y: -6…10
            """);

        Assert.Equal("Парабола и права", spec.Title);
        Assert.Equal(new[] { "y = x^2 - 4", "g(x) = 2x + 1" }, spec.Functions.Select(f => f.Label));
        Assert.Equal(new[] { 3.0 }, spec.VerticalLines);
        Assert.Equal(new GraphPoint(2, 0, "A"), spec.Points[0]);
        Assert.Equal(new GraphPoint(1.5, -2, null), spec.Points[1]);
        Assert.Equal((-5.0, 5.0), (spec.XMin, spec.XMax));
        Assert.Equal((-6.0, 10.0), spec.YRange);
    }

    [Fact]
    public void Parse_Defaults_AreMinusTenToTenAndFittedY()
    {
        var spec = GraphSpec.Parse("y = x");

        Assert.Equal((-10.0, 10.0), (spec.XMin, spec.XMax));
        Assert.Null(spec.YRange);
        Assert.Null(spec.Title);
    }

    [Fact]
    public void Parse_PointWithCommas_UsesTheCommaAsSeparator()
    {
        var spec = GraphSpec.Parse("точка: (2, 3) B");

        Assert.Equal(new GraphPoint(2, 3, "B"), spec.Points[0]);
    }

    [Fact]
    public void Parse_ValuesWithoutX_MayUsePiAndRoots()
    {
        var spec = GraphSpec.Parse("y = sin(x)\nx: -2pi..2π\nx = pi/2\nточка: (√(2); 1) M");

        Assert.Equal(-2 * Math.PI, spec.XMin, 9);
        Assert.Equal(2 * Math.PI, spec.XMax, 9);
        Assert.Equal(Math.PI / 2, spec.VerticalLines[0], 9);
        Assert.Equal(Math.Sqrt(2), spec.Points[0].X, 9);
        Assert.Equal("M", spec.Points[0].Label);
    }

    [Fact]
    public void Parse_DecimalRange_IsSplitAtTheDots()
    {
        var spec = GraphSpec.Parse("y = x\nx: -1.5..2,5");

        Assert.Equal((-1.5, 2.5), (spec.XMin, spec.XMax));
    }

    [Fact]
    public void Parse_LongTitleAndLabel_AreShortened()
    {
        var spec = GraphSpec.Parse("заглавие: " + new string('а', 150) + "\nточка: (1; 1) " + new string('б', 40));

        Assert.Equal(100, spec.Title!.Length);
        Assert.Equal(20, spec.Points[0].Label!.Length);
    }

    [Theory]
    [InlineData("", "няма какво да се начертае")]
    [InlineData("# само коментар", "няма какво да се начертае")]
    [InlineData("y = x\nтова не е ред", "ред 2: не е разпознат")]
    [InlineData("y = sinn(x)", "ред 1: непознато име")]
    [InlineData("y = x\nx: 5..-5", "ред 2: началото на интервала")]
    [InlineData("y = x\nx: от 1 до 5", "интервалът се записва")]
    [InlineData("y = x\nx: 1..2x", "„2x“ не е число")]
    [InlineData("y = x\nx: 1..1/0", "„1/0“ не е число")]
    [InlineData("точка: 2; 3", "точката се записва")]
    [InlineData("точка: (1; 2; 3)", "точката се записва")]
    [InlineData("точка: (а; 2)", "„а“ не е число")]
    [InlineData("y = x\nx: -2000000..5", "числата трябва да са между")]
    public void Parse_Invalid_ThrowsWithLineAndReason(string source, string reason)
    {
        var error = Assert.Throws<GraphException>(() => GraphSpec.Parse(source));

        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void Parse_MoreThanSixLines_IsRefused()
    {
        var source = string.Join("\n", Enumerable.Range(1, 7).Select(i => $"y = x + {i}"));

        var error = Assert.Throws<GraphException>(() => GraphSpec.Parse(source));

        Assert.Contains("ред 7", error.Message);
        Assert.Contains("най-много 6 линии", error.Message);
    }

    [Fact]
    public void Parse_MoreThanTwentyPoints_IsRefused()
    {
        var source = string.Join("\n", Enumerable.Range(1, 21).Select(i => $"точка: ({i}; 0)"));

        var error = Assert.Throws<GraphException>(() => GraphSpec.Parse(source));

        Assert.Contains("най-много 20 точки", error.Message);
    }

    [Fact]
    public void Parse_TooManyLines_IsRefused()
    {
        var source = string.Join("\n", Enumerable.Repeat("# ред", 41));

        var error = Assert.Throws<GraphException>(() => GraphSpec.Parse(source));

        Assert.Contains("по-дълъг от 40 реда", error.Message);
    }
}
