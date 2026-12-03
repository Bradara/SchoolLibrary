using SchoolLibrary.Services.Markdown;

namespace SchoolLibrary.Tests.Services;

public class MarkdownCodeTests
{
    private readonly MarkdigMarkdownRenderer _renderer = new();

    [Fact]
    public void Render_CSharpBlock_IsColored()
    {
        var html = _renderer.RenderToHtml("```csharp\n// сбор\nint x = 5;\nConsole.WriteLine(\"Здравей\");\n```");

        Assert.Contains("<pre class=\"sl-code\" data-lang=\"C#\"><code>", html);
        Assert.Contains("<span class=\"tok-comment\">// сбор</span>", html);
        Assert.Contains("<span class=\"tok-keyword\">int</span>", html);
        Assert.Contains("<span class=\"tok-string\">&quot;Здравей&quot;</span>", html);
        Assert.DoesNotContain("language-csharp", html);
    }

    [Theory]
    [InlineData("python", "Python", "def")]
    [InlineData("py", "Python", "def")]
    [InlineData("c#", "C#", "class")]
    [InlineData("cs", "C#", "class")]
    [InlineData("java", "Java", "class")]
    [InlineData("js", "JavaScript", "function")]
    [InlineData("cpp", "C++", "int")]
    [InlineData("sql", "SQL", "SELECT")]
    public void Render_KnownLanguages_AreColored(string name, string label, string keyword)
    {
        var html = _renderer.RenderToHtml($"```{name}\n{keyword} x\n```");

        Assert.Contains($"data-lang=\"{label}\"", html);
        Assert.Contains("class=\"tok-", html);
    }

    [Fact]
    public void Render_CodeIsStillEncoded()
    {
        var html = _renderer.RenderToHtml("```python\nprint(\"<script>alert(1)</script>\")  # <img src=x onerror=alert(1)>\n```");

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("&lt;img", html);
    }

    [Fact]
    public void Render_TextIsKeptExactly()
    {
        const string code = "if x < 3 and y > 2:\n    s = 'a & b'\n    print(s)";
        var html = _renderer.RenderToHtml("```python\n" + code + "\n```");

        var text = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", string.Empty));
        Assert.Equal(code, text.Trim());
    }

    [Fact]
    public void Render_UnknownLanguageOrNone_StaysPlain()
    {
        var unknown = _renderer.RenderToHtml("```brainfuck\n+++\n```");
        var none = _renderer.RenderToHtml("```\nint x = 5;\n```");

        Assert.DoesNotContain("sl-code", unknown);
        Assert.DoesNotContain("tok-", unknown);
        Assert.Contains("<pre><code>int x = 5;", none);
    }

    [Fact]
    public void Render_VeryLongBlock_StaysPlainButMarked()
    {
        var code = string.Join("\n", Enumerable.Repeat("int x = 5;", MarkdownCode.MaxHighlightedLength / 10 + 10));

        var html = _renderer.RenderToHtml("```csharp\n" + code + "\n```");

        Assert.Contains("data-lang=\"C#\"", html);
        Assert.DoesNotContain("tok-", html);
    }

    [Fact]
    public void Highlight_LeavesGraphsAndOtherHtmlAlone()
    {
        const string html = "<p>текст</p><pre class=\"mermaid\">graph TD</pre>";

        Assert.Same(html, MarkdownCode.Highlight(html));
    }

    [Fact]
    public void Render_CodeInsideText_IsNotColored()
    {
        var html = _renderer.RenderToHtml("Пример: `int x = 5;`");

        Assert.Contains("<code>int x = 5;</code>", html);
        Assert.DoesNotContain("tok-", html);
    }
}
