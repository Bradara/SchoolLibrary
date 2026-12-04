using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.Routing;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Extensions;

/// <summary>
/// Writes a question text with its pictures in place of the <c>[[img:N]]</c> markers. The text parts are
/// HTML-encoded (the text never holds HTML) and nothing else is added, so the result can sit inside a
/// heading or a <c>white-space: pre-line</c> block without stray line breaks.
/// A question written in Markdown is rendered and sanitized on the server (the same renderer as the
/// documents) into a <c>div.sl-markdown.sl-question-md</c>; its markers are replaced in the HTML and the
/// unplaced pictures go at its end. Formulas and diagrams are drawn in the browser (sl-question-markdown.js).
/// </summary>
public static class QuestionTextExtensions
{
    public static IHtmlContent QuestionText(this IHtmlHelper html, Question question, bool compact = false)
        => html.QuestionText(QuestionTextModel.ForText(question, compact));

    public static IHtmlContent QuestionStatement(this IHtmlHelper html, Question question, bool compact = false)
        => html.QuestionText(QuestionTextModel.ForStatement(question, compact));

    public static IHtmlContent QuestionText(this IHtmlHelper html, QuestionTextModel model)
    {
        var url = html.ViewContext.HttpContext.RequestServices
            .GetRequiredService<IUrlHelperFactory>()
            .GetUrlHelper(html.ViewContext);
        var css = model.Compact ? "question-image is-compact" : "question-image";

        if (model.Markdown != null)
        {
            return MarkdownText(html, model, url, css);
        }

        var content = new HtmlContentBuilder();
        foreach (var part in model.Parts)
        {
            if (part.Image == null)
            {
                content.Append(part.Text);
            }
            else
            {
                AppendImage(content, url, part.Image, css);
            }
        }

        foreach (var image in model.After)
        {
            AppendImage(content, url, image, css);
        }

        return content;
    }

    private static IHtmlContent MarkdownText(IHtmlHelper html, QuestionTextModel model, IUrlHelper url, string css)
    {
        var services = html.ViewContext.HttpContext.RequestServices;
        var renderer = services.GetRequiredService<IMarkdownRenderer>();
        var encoder = services.GetService<HtmlEncoder>() ?? HtmlEncoder.Default;
        var byNumber = model.Images.GroupBy(i => i.Number).ToDictionary(g => g.Key, g => g.First());
        var body = QuestionImageMarkers.ReplaceInHtml(renderer.RenderToHtml(model.Markdown!),
            number => byNumber.TryGetValue(number, out var image) ? ImageHtml(url, image, css, encoder) : string.Empty);

        var content = new HtmlContentBuilder();
        content.AppendHtml(model.Compact
            ? "<div class=\"sl-markdown sl-question-md is-compact\">"
            : "<div class=\"sl-markdown sl-question-md\">");
        content.AppendHtml(body);
        foreach (var image in model.After)
        {
            AppendImage(content, url, image, css);
        }

        content.AppendHtml("</div>");
        return content;
    }

    private static string ImageHtml(IUrlHelper url, QuestionImage image, string css, HtmlEncoder encoder)
    {
        var content = new HtmlContentBuilder();
        AppendImage(content, url, image, css);
        using var writer = new StringWriter();
        content.WriteTo(writer, encoder);
        return writer.ToString();
    }

    private static void AppendImage(HtmlContentBuilder content, IUrlHelper url, QuestionImage image, string css)
    {
        if (QuestionImageFiles.FileIdOf(image.StorageKey) is not { } fileId)
        {
            return;
        }

        var tag = new TagBuilder("img") { TagRenderMode = TagRenderMode.SelfClosing };
        tag.Attributes["src"] = url.Action("Image", "Quizzes", new { area = "", id = fileId.ToString("N") });
        tag.Attributes["alt"] = image.AltText ?? $"Изображение {image.Number}";
        tag.Attributes["class"] = css;
        tag.Attributes["loading"] = "lazy";
        content.AppendHtml(tag);
    }
}
