using System.Text.RegularExpressions;
using SchoolLibrary.Services.Markdown.Graphs;

namespace SchoolLibrary.Tests.Services.Graphs;

public class GraphSvgWriterTests
{
    [Fact]
    public void Write_DrawsCurvesLinesPointsAndLegend()
    {
        var spec = GraphSpec.Parse("заглавие: Тест\ny = x^2\nx = 1\nточка: (0; 0) O");

        var html = GraphSvgWriter.Write(spec, 1);

        Assert.StartsWith("<figure class=\"sl-graph\">", html);
        Assert.Contains("<figcaption class=\"sl-graph-title\">Тест</figcaption>", html);
        Assert.Contains("<path class=\"curve s1\"", html);
        Assert.Contains("<line class=\"curve s2\"", html);
        Assert.Contains("<circle class=\"point\"", html);
        Assert.Contains(">O</text>", html);
        Assert.Contains("<li class=\"s1\">", html);
        Assert.Contains("y = x^2</li>", html);
        Assert.Contains("x = 1</li>", html);
        Assert.Contains("clipPath id=\"sl-graph-1-clip\"", html);
        Assert.Contains("aria-label=\"Графика: y = x^2; x = 1; точка O (0; 0)\"", html);
    }

    [Fact]
    public void Write_EncodesEveryText()
    {
        var spec = GraphSpec.Parse("заглавие: <script>alert(1)</script>\nточка: (1; 1) <b>\ny = x");

        var html = GraphSvgWriter.Write(spec, 1);

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void Write_PointOutOfView_IsLeftOut()
    {
        var spec = GraphSpec.Parse("y = x\nx: -1..1\ny: -1..1\nточка: (5; 5) Далеч");

        var html = GraphSvgWriter.Write(spec, 1);

        Assert.DoesNotContain("<circle", html);
        Assert.DoesNotContain(">Далеч</text>", html);
    }

    [Fact]
    public void Write_AsymptoteBreaksTheCurve()
    {
        // 1/x jumps from −∞ to +∞ at 0: the path starts a new piece there instead of a vertical line
        var html = GraphSvgWriter.Write(GraphSpec.Parse("y = 1/x\ny: -5..5"), 1);
        var path = Regex.Match(html, "<path class=\"curve s1\" d=\"(?<d>[^\"]+)\"").Groups["d"].Value;

        Assert.True(path.Count(c => c == 'M') >= 2);
    }

    [Fact]
    public void Write_NoValue_BreaksTheCurve()
    {
        // √x has no value left of 0, so the curve starts at 0 (the first move is in the middle)
        var html = GraphSvgWriter.Write(GraphSpec.Parse("y = √x\nx: -4..4"), 1);
        var path = Regex.Match(html, "d=\"M(?<x>[0-9.]+),").Groups["x"].Value;

        Assert.True(double.Parse(path, System.Globalization.CultureInfo.InvariantCulture) > 250);
    }

    [Fact]
    public void Write_CoordinatesStaySmall()
    {
        var html = GraphSvgWriter.Write(GraphSpec.Parse("y = 10^x\ny: 0..10"), 1);

        Assert.DoesNotContain("E+", html);
        Assert.DoesNotMatch(@"[0-9]{6,}", html);
    }

    [Fact]
    public void FitY_Parabola_StartsAtZeroAndCoversTheTop()
    {
        var (min, max) = GraphSvgWriter.FitY(GraphSpec.Parse("y = x^2\nx: -3..3"));

        Assert.True(min < 0 && min > -1);
        Assert.True(max >= 9);
    }

    [Fact]
    public void FitY_Asymptote_KeepsTheUsefulPart()
    {
        var (min, max) = GraphSvgWriter.FitY(GraphSpec.Parse("y = tan(x)"));

        Assert.True(max - min < 200);
    }

    [Fact]
    public void FitY_NothingToFit_IsMinusTenToTen()
    {
        Assert.Equal((-10.0, 10.0), GraphSvgWriter.FitY(GraphSpec.Parse("x = 2")));
    }

    [Fact]
    public void FitY_Constant_GetsSomeRoom()
    {
        var (min, max) = GraphSvgWriter.FitY(GraphSpec.Parse("y = 3"));

        Assert.True(min < 3 && max > 3);
    }

    [Theory]
    [InlineData(20, 10, 2)]
    [InlineData(10, 10, 1)]
    [InlineData(1, 8, 0.1)]
    [InlineData(70, 8, 10)]
    [InlineData(35, 8, 5)]
    public void NiceStep_IsOneTwoOrFiveTimesAPowerOfTen(double span, int wanted, double expected)
    {
        Assert.Equal(expected, GraphSvgWriter.NiceStep(span, wanted), 9);
    }

    [Theory]
    [InlineData(-2, 1, "−2")]
    [InlineData(2.5, 0.5, "2,5")]
    [InlineData(0.30000000000000004, 0.1, "0,3")]
    [InlineData(-0.0000001, 0.1, "0")]
    [InlineData(1000, 100, "1000")]
    public void Label_IsWrittenTheBulgarianWay(double value, double step, string expected)
    {
        Assert.Equal(expected, GraphSvgWriter.Label(value, step));
    }

    [Fact]
    public void WriteError_ShowsTheReasonAndTheEncodedSource()
    {
        var html = GraphSvgWriter.WriteError("y = <x>", "ред 1: грешка");

        Assert.Contains("Графиката не може да се начертае: ред 1: грешка", html);
        Assert.Contains("<pre>y = &lt;x&gt;</pre>", html);
    }
}
