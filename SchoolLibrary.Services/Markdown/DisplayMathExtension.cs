using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Renderers;
using Markdig.Renderers.Html;

namespace SchoolLibrary.Services.Markdown;

/// <summary>
/// Markdig writes every inline formula as <c>\( … \)</c>, also <c>$$ … $$</c> inside a paragraph.
/// This extension keeps the double dollar meaning "on its own line": such a formula is written as
/// <c>\[ … \]</c>, and the browser renders it in display mode. Add it after the math extension.
/// </summary>
public class DisplayMathExtension : IMarkdownExtension
{
    public void Setup(MarkdownPipelineBuilder pipeline)
    {
    }

    // Markdig's renderer interface (not SchoolLibrary's IMarkdownRenderer of the same name)
    public void Setup(MarkdownPipeline pipeline, Markdig.Renderers.IMarkdownRenderer renderer)
    {
        if (renderer is HtmlRenderer html)
        {
            html.ObjectRenderers.ReplaceOrAdd<HtmlMathInlineRenderer>(new DisplayAwareMathInlineRenderer());
        }
    }

    private sealed class DisplayAwareMathInlineRenderer : HtmlObjectRenderer<MathInline>
    {
        protected override void Write(HtmlRenderer renderer, MathInline obj)
        {
            var display = obj.DelimiterCount >= 2;

            if (renderer.EnableHtmlForInline)
            {
                renderer.Write("<span").WriteAttributes(obj).Write('>').Write(display ? "\\[" : "\\(");
            }

            renderer.WriteEscape(ref obj.Content);

            if (renderer.EnableHtmlForInline)
            {
                renderer.Write(display ? "\\]" : "\\)").Write("</span>");
            }
        }
    }
}
