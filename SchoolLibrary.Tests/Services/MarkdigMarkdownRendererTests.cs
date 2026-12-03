using SchoolLibrary.Services.Markdown;

namespace SchoolLibrary.Tests.Services;

public class MarkdigMarkdownRendererTests
{
    private readonly MarkdigMarkdownRenderer _renderer = new();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void RenderToHtml_BlankInput_ReturnsEmpty(string? markdown)
    {
        Assert.Equal(string.Empty, _renderer.RenderToHtml(markdown!));
    }

    [Fact]
    public void RenderToHtml_Heading_BecomesHeadingTag()
    {
        var html = _renderer.RenderToHtml("# Заглавие");

        Assert.Contains("<h1", html);
        Assert.Contains("Заглавие", html);
    }

    [Fact]
    public void RenderToHtml_Emphasis_BecomesStrong()
    {
        Assert.Contains("<strong>важно</strong>", _renderer.RenderToHtml("Това е **важно**."));
    }

    [Fact]
    public void RenderToHtml_SafeLink_IsKept()
    {
        var html = _renderer.RenderToHtml("[сайт](https://example.com)");

        Assert.Contains("href=\"https://example.com\"", html);
    }

    [Fact]
    public void RenderToHtml_RawScript_IsNotEmittedAsHtml()
    {
        var html = _renderer.RenderToHtml("Текст <script>alert('xss')</script> още текст");

        Assert.DoesNotContain("<script", html);
    }

    [Fact]
    public void RenderToHtml_JavascriptLink_IsStripped()
    {
        var html = _renderer.RenderToHtml("[натисни](javascript:alert('xss'))");

        Assert.DoesNotContain("javascript:", html);
    }

    [Fact]
    public void RenderToHtml_GenericAttributes_AreNotApplied()
    {
        var html = _renderer.RenderToHtml(
            "Текст {style=\"position:fixed;z-index:9999;background:url(https://evil.example/x.png)\"}\n\n" +
            "[връзка](https://example.com){target=_blank}");

        // The braces stay as text: no attribute is set on the paragraph or the link
        Assert.DoesNotContain(" style=", html);
        Assert.DoesNotContain(" target=", html);
        Assert.Contains("<a href=\"https://example.com\">връзка</a>", html);
    }

    [Fact]
    public void RenderToHtml_TableAlignment_IsKept()
    {
        var html = _renderer.RenderToHtml("| ляво | център | дясно |\n|:--|:-:|--:|\n| 1 | 2 | 3 |");

        Assert.Contains("text-align: left", html);
        Assert.Contains("text-align: center", html);
        Assert.Contains("text-align: right", html);
    }

    [Fact]
    public void RenderToHtml_RawImgWithOnError_IsNotEmittedAsHtml()
    {
        // Raw HTML is disabled, so the tag is escaped to text and never becomes a real <img onerror=...>
        var html = _renderer.RenderToHtml("<img src=x onerror=alert('xss')>");

        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void RenderToHtml_ExternalImage_IsKept()
    {
        var html = _renderer.RenderToHtml("![схема](https://example.com/diagram.png)");

        Assert.Contains("src=\"https://example.com/diagram.png\"", html);
    }

    [Fact]
    public void RenderToHtml_PictureFromTheSite_IsKept()
    {
        // Pictures uploaded in the editor are referred to by a site-relative address
        var html = _renderer.RenderToHtml("![схема](/Resources/Image/0f8fad5bd9cb469fa16570867728950e)");

        Assert.Contains("<img src=\"/Resources/Image/0f8fad5bd9cb469fa16570867728950e\" alt=\"схема\"", html);
    }

    [Fact]
    public void RenderToHtml_EmbeddedDataImage_IsKept()
    {
        // 1x1 transparent PNG as a data URI, the way a self-contained export embeds pictures
        const string dataUri = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

        var html = _renderer.RenderToHtml($"![точка]({dataUri})");

        Assert.Contains("data:image/png;base64", html);
    }

    [Fact]
    public void RenderToHtml_NonImageDataUri_IsStripped()
    {
        // data:text/html is a phishing/XSS vector and must not survive, even written as an image
        var html = _renderer.RenderToHtml("![x](data:text/html,<h1>hi</h1>)");

        Assert.DoesNotContain("data:text/html", html);
    }

    [Fact]
    public void RenderToHtml_InlineMath_KeepsTheMathClassAndSource()
    {
        var html = _renderer.RenderToHtml("Лицето е $S = \\frac{a \\cdot h}{2}$ кв. единици.");

        Assert.Contains("<span class=\"math\">", html);
        Assert.Contains("\\frac{a \\cdot h}{2}", html);
    }

    [Fact]
    public void RenderToHtml_BlockMath_KeepsTheMathClassAndSource()
    {
        var html = _renderer.RenderToHtml("$$\nx^2 + y^2 = r^2\n$$");

        Assert.Contains("<div class=\"math\">", html);
        Assert.Contains("x^2 + y^2 = r^2", html);
    }

    [Fact]
    public void RenderToHtml_DoubleDollarInsideParagraph_IsMarkedAsDisplay()
    {
        var html = _renderer.RenderToHtml("Сумата е $$\\sum_{i=1}^{n} i$$ и $x$.");

        Assert.Contains("<span class=\"math\">\\[\\sum_{i=1}^{n} i\\]</span>", html);
        Assert.Contains("<span class=\"math\">\\(x\\)</span>", html);
    }

    [Fact]
    public void RenderToHtml_MathWithAngleBrackets_IsEncoded()
    {
        // The formula source stays text: "<" inside it can never become a tag
        var html = _renderer.RenderToHtml("$a < b > c$ и $<img src=x onerror=alert(1)>$");

        Assert.Contains("class=\"math\"", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;", html);
    }

    [Fact]
    public void RenderToHtml_OtherClasses_AreStripped()
    {
        // Code fences get class="language-…" from Markdig; an unknown language loses it
        var html = _renderer.RenderToHtml("```text\nvar x = 1;\n```");

        Assert.DoesNotContain("class=", html);
    }

    [Fact]
    public void RenderToHtml_MermaidBlock_KeepsTheClassAndEncodesTheSource()
    {
        var html = _renderer.RenderToHtml("```mermaid\nflowchart LR\n  A --> B[\"<img src=x onerror=alert(1)>\"]\n```");

        Assert.Contains("<pre class=\"mermaid\">", html);
        Assert.Contains("A --&gt; B", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void HasDiagrams_IsTrueOnlyForMermaidBlocks()
    {
        Assert.True(MarkdownFeatures.HasDiagrams(_renderer.RenderToHtml("```mermaid\npie\n  \"А\" : 1\n```")));
        Assert.False(MarkdownFeatures.HasDiagrams(_renderer.RenderToHtml("```\nmermaid\n```")));
        Assert.False(MarkdownFeatures.HasDiagrams(_renderer.RenderToHtml("Текст `<pre class=\"mermaid\">` в код.")));
        Assert.False(MarkdownFeatures.HasDiagrams(null));
    }

    [Fact]
    public void HasMath_IsTrueOnlyForRenderedFormulas()
    {
        Assert.True(MarkdownFeatures.HasMath(_renderer.RenderToHtml("Формула $x^2$.")));
        Assert.True(MarkdownFeatures.HasMath(_renderer.RenderToHtml("$$\nx\n$$")));
        Assert.False(MarkdownFeatures.HasMath(_renderer.RenderToHtml("Цена 5 лв. и `class=\"math\"` в код.")));
        Assert.False(MarkdownFeatures.HasMath(null));
    }

    [Fact]
    public void RenderToHtml_YamlFrontMatter_IsNotShownAsText()
    {
        var markdown = "---\nsource: https://example.com/page\ntitle: Урок\n---\n# Съдържание";

        var html = _renderer.RenderToHtml(markdown);

        Assert.Contains("<h1", html);
        Assert.Contains("Съдържание", html);
        Assert.DoesNotContain("source:", html);
    }
}
