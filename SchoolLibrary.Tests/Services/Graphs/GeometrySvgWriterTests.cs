using System.Globalization;
using System.Text.RegularExpressions;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Markdown.Graphs;

namespace SchoolLibrary.Tests.Services.Graphs;

public class GeometrySvgWriterTests
{
    private const string Triangle = """
        заглавие: Триъгълник ABC
        A = (0; 0)
        B = (6; 0)
        C = (2; 4)
        H = (2; 0)
        триъгълник: ABC
        отсечка: CH h
        ъгъл: BAC α
        ъгъл: CHB
        """;

    private static string Draw(string source) => GeometrySvgWriter.Write(GeometrySpec.Parse(source), 1);

    [Fact]
    public void Write_DrawsTheFigures_PointsAndNames()
    {
        var svg = Draw(Triangle);

        Assert.StartsWith("<figure class=\"sl-graph sl-geometry\">", svg);
        Assert.Contains("<figcaption class=\"sl-graph-title\">Триъгълник ABC</figcaption>", svg);
        Assert.Contains("class=\"geo-fill s1\"", svg);
        Assert.Contains("<polygon class=\"geo-line s1\"", svg);
        Assert.Contains("<line class=\"geo-line s2\"", svg);
        Assert.Equal(4, Regex.Matches(svg, "<circle class=\"point\"").Count);
        foreach (var name in new[] { "A", "B", "C", "H", "h", "α" })
        {
            Assert.Contains($">{name}</text>", svg);
        }

        Assert.Contains("aria-label=\"Чертеж: триъгълник ABC; отсечка CH; ъгъл BAC; ъгъл CHB\"", svg);
    }

    [Fact]
    public void Write_RightAngle_IsASquare_OtherAnglesAnArc()
    {
        var svg = Draw(Triangle);
        var angles = Regex.Matches(svg, "<path class=\"geo-angle\" d=\"([^\"]*)\"").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(2, angles.Count);
        Assert.Contains(" A", angles[0]);       // BAC: an arc
        Assert.DoesNotContain(" A", angles[1]); // CHB: 90°, a square
    }

    [Fact]
    public void Write_KeepsTheSameScaleOnBothAxes()
    {
        var svg = Draw("A = (0; 0)\nB = (10; 0)\nC = (0; 2)\nокръжност: A 1");

        // The circle is drawn with one radius: a circle and not an ellipse
        Assert.Matches("<circle class=\"geo-line s1\" cx=\"[0-9.]+\" cy=\"[0-9.]+\" r=\"[0-9.]+\"/>", svg);

        var viewBox = Regex.Match(svg, "viewBox=\"0 0 ([0-9.]+) ([0-9.]+)\"");
        var width = double.Parse(viewBox.Groups[1].Value, CultureInfo.InvariantCulture);
        var height = double.Parse(viewBox.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.True(width <= 560 && height <= 420);
        Assert.True(width > height * 2, "a wide drawing gives a wide picture");
    }

    [Fact]
    public void Write_Axes_AddGridAndNumbers()
    {
        Assert.DoesNotContain("class=\"grid\"", Draw(Triangle));

        var svg = Draw("A = (1; 1)\nB = (4; 3)\nотсечка: AB\nоси: да");

        Assert.Contains("class=\"grid\"", svg);
        Assert.Contains("class=\"ticks\"", svg);
        Assert.Contains(">0</text>", svg);
    }

    [Fact]
    public void Write_LinesAndRays_AreClippedToTheFrame()
    {
        var svg = Draw("A = (0; 0)\nB = (1; 1)\nправа: AB\nлъч: BA");

        Assert.Contains("clip-path=\"url(#sl-geometry-1-clip)\"", svg);
        Assert.Equal(2, Regex.Matches(svg, "<line class=\"geo-line").Count);
    }

    [Fact]
    public void Write_TextIsEncoded()
    {
        var svg = Draw("заглавие: <b>x</b>\nA = (0; 0)\nB = (1; 0)\nотсечка: AB <i>");

        Assert.DoesNotContain("<b>", svg);
        Assert.DoesNotContain("<i>", svg);
        Assert.Contains("&lt;b&gt;x&lt;/b&gt;", svg);
    }

    [Fact]
    public void Write_UsesInvariantNumbers()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("bg-BG");
            var svg = Draw("A = (0,5; 0)\nB = (3; 1,25)\nотсечка: AB");

            Assert.DoesNotMatch("(x|y|cx|cy|r|x1|y1|x2|y2)=\"[0-9]+,[0-9]", svg);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Write_OnePointOrOneLine_DoesNotBreak()
    {
        Assert.Contains("<circle class=\"point\"", Draw("A = (5; 5)"));
        Assert.Contains("<line class=\"geo-line", Draw("A = (0; 0)\nB = (0; 4)\nотсечка: AB"));
    }

    [Fact]
    public void Render_GeometryBlock_BecomesADrawing()
    {
        var html = new MarkdigMarkdownRenderer().RenderToHtml("Текст\n\n```geometry\nA = (0; 0)\nB = (1; 0)\nотсечка: AB\n```");

        Assert.Contains("<figure class=\"sl-graph sl-geometry\">", html);
        Assert.DoesNotContain("language-geometry", html);
    }

    [Fact]
    public void Render_InvalidGeometry_ShowsTheErrorBox()
    {
        var html = new MarkdigMarkdownRenderer().RenderToHtml("```geometry\nA = (0; 0)\nотсечка: A<img src=x onerror=alert(1)>\n```");

        Assert.Contains("Чертежът не може да се направи", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void Render_GraphsAndDrawings_ShareTheLimit()
    {
        var blocks = Enumerable.Range(0, MarkdownGraphs.MaxGraphs + 1)
            .Select(i => i % 2 == 0 ? "```graph\ny = x\n```" : "```geometry\nA = (0; 0)\n```");

        var html = new MarkdigMarkdownRenderer().RenderToHtml(string.Join("\n\n", blocks));

        Assert.Equal(MarkdownGraphs.MaxGraphs, Regex.Matches(html, "<figure").Count);
        Assert.Contains("графики и чертежа", html);
    }
}
