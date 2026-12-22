using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using SchoolLibrary.Services.Markdown;

namespace SchoolLibrary.Extensions;

/// <summary>A short Markdown text (a course description) rendered and sanitized on the server.</summary>
public static class MarkdownHtmlExtensions
{
    /// <summary>
    /// The text as sanitized HTML in a <c>sl-markdown sl-question-md</c> block, so the page script draws its
    /// formulas and diagrams like in a question; nothing for an empty text.
    /// </summary>
    public static IHtmlContent MarkdownBlock(this IHtmlHelper html, string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return HtmlString.Empty;
        }

        var renderer = html.ViewContext.HttpContext.RequestServices.GetRequiredService<IMarkdownRenderer>();
        var content = new HtmlContentBuilder();
        content.AppendHtml("<div class=\"sl-markdown sl-question-md\">");
        content.AppendHtml(renderer.RenderToHtml(markdown));
        content.AppendHtml("</div>");
        return content;
    }
}
