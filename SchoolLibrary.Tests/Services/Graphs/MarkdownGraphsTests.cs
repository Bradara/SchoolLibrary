using System.Text.RegularExpressions;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Markdown.Graphs;

namespace SchoolLibrary.Tests.Services.Graphs;

public class MarkdownGraphsTests
{
    private readonly MarkdigMarkdownRenderer _renderer = new();

    [Fact]
    public void Render_GraphBlock_BecomesAFigure()
    {
        var html = _renderer.RenderToHtml("Текст\n\n```graph\ny = x^2 - 4\n```\n\nОще");

        Assert.Contains("<figure class=\"sl-graph\">", html);
        Assert.Contains("y = x^2 - 4</li>", html);
        Assert.DoesNotContain("language-graph", html);
    }

    [Fact]
    public void Render_InvalidGraph_ShowsTheErrorBox()
    {
        var html = _renderer.RenderToHtml("```graph\ny = <img src=x onerror=alert(1)>\n```");

        Assert.Contains("sl-graph-error", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void Render_GraphTextOutsideABlock_StaysText()
    {
        var html = _renderer.RenderToHtml("Пример: `<pre><code class=\"language-graph\">y = x</code></pre>`");

        Assert.DoesNotContain("<figure", html);
    }

    [Fact]
    public void Render_TwoGraphs_GetDifferentClipIds()
    {
        var html = _renderer.RenderToHtml("```graph\ny = x\n```\n\n```graph\ny = -x\n```");

        Assert.Contains("sl-graph-1-clip", html);
        Assert.Contains("sl-graph-2-clip", html);
    }

    [Fact]
    public void Render_TooManyGraphs_StopsAtTheLimit()
    {
        var markdown = string.Join("\n\n", Enumerable.Repeat("```graph\ny = x\n```", MarkdownGraphs.MaxGraphs + 1));

        var html = _renderer.RenderToHtml(markdown);

        Assert.Equal(MarkdownGraphs.MaxGraphs, Regex.Matches(html, "<figure").Count);
        Assert.Contains("най-много 20 графики", html);
    }

    [Fact]
    public void Render_OtherCodeBlocks_AreUntouched()
    {
        var html = _renderer.RenderToHtml("```python\nprint(1)\n```");

        Assert.Contains("<pre><code>print(1)", html);
    }
}
