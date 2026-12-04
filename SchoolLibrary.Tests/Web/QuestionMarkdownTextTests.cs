using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Extensions;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>Showing a question written in Markdown: rendered and sanitized, with its pictures in place.</summary>
public class QuestionMarkdownTextTests
{
    private static readonly Guid FileId = Guid.Parse("0123456789abcdef0123456789abcdef");

    private static QuestionImage Image(int number, string? alt = null) => new()
    {
        Number = number,
        StorageKey = $"{QuestionImageFiles.KeyPrefix}{FileId:N}.png",
        FileName = "image.png",
        ContentType = "image/png",
        SizeBytes = 8,
        AltText = alt
    };

    private static Question Question(string text, string? statement = null, TextFormat format = TextFormat.Markdown,
        params QuestionImage[] images) => new()
    {
        Text = text,
        Statement = statement,
        TextFormat = format,
        Type = statement == null ? QuestionType.SingleChoice : QuestionType.Code,
        Images = images.ToList()
    };

    private static IHtmlHelper Html()
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.Action(It.IsAny<UrlActionContext>())).Returns($"/Quizzes/Image/{FileId:N}");
        var factory = new Mock<IUrlHelperFactory>();
        factory.Setup(f => f.GetUrlHelper(It.IsAny<ActionContext>())).Returns(url.Object);

        var services = new ServiceCollection()
            .AddSingleton(factory.Object)
            .AddSingleton<IMarkdownRenderer, MarkdigMarkdownRenderer>()
            .AddSingleton(HtmlEncoder.Create(UnicodeRanges.All))
            .BuildServiceProvider();
        var viewContext = new ViewContext { HttpContext = new DefaultHttpContext { RequestServices = services } };

        var html = new Mock<IHtmlHelper>();
        html.SetupGet(h => h.ViewContext).Returns(viewContext);
        return html.Object;
    }

    private static string Render(IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, HtmlEncoder.Create(UnicodeRanges.All));
        return writer.ToString();
    }

    [Fact]
    public void ReplaceInHtml_ReplacesEveryMarker()
    {
        var html = QuestionImageMarkers.ReplaceInHtml("<p>а [[img:1]] б [[img:12]]</p>", n => $"<i>{n}</i>");

        Assert.Equal("<p>а <i>1</i> б <i>12</i></p>", html);
    }

    [Fact]
    public void Model_MarkdownText_CarriesSource()
    {
        var model = QuestionTextModel.ForText(Question("**Кое** е вярно?"));

        Assert.True(model.IsMarkdown);
        Assert.Equal("**Кое** е вярно?", model.Markdown);
    }

    [Fact]
    public void Model_PlainText_HasNoSource()
    {
        Assert.False(QuestionTextModel.ForText(Question("**Кое**", format: TextFormat.Plain)).IsMarkdown);
    }

    [Fact]
    public void Model_CodeQuestion_TitleStaysPlain_TaskIsMarkdown()
    {
        var question = Question("Сума", "Прочетете **две** числа.");

        Assert.False(QuestionTextModel.ForText(question).IsMarkdown);
        Assert.True(QuestionTextModel.ForStatement(question).IsMarkdown);
    }

    [Fact]
    public void Html_RendersMarkdown_InQuestionBlock()
    {
        var html = Render(Html().QuestionText(Question("Колко е **2 + 2**?\n\n- а\n- б")));

        Assert.StartsWith("<div class=\"sl-markdown sl-question-md\">", html);
        Assert.Contains("<strong>2 + 2</strong>", html);
        Assert.Contains("<li>а</li>", html);
        Assert.EndsWith("</div>", html);
    }

    [Fact]
    public void Html_KeepsFormulaForTheBrowser()
    {
        var html = Render(Html().QuestionText(Question("Пресметнете $\\frac{1}{2}$.")));

        Assert.Contains("<span class=\"math\">", html);
    }

    [Fact]
    public void Html_RawHtmlAndScriptLinks_AreRemoved()
    {
        var html = Render(Html().QuestionText(Question("<script>alert(1)</script> [връзка](javascript:alert(1))")));

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("javascript:", html);
    }

    [Fact]
    public void Html_PutsPictureInPlaceOfMarker_AndUnplacedAtTheEnd()
    {
        var html = Render(Html().QuestionText(Question("Виж [[img:1]] тук", null, TextFormat.Markdown,
            Image(1, "Стек"), Image(2))));

        Assert.Contains($"<p>Виж <img alt=\"Стек\" class=\"question-image\" loading=\"lazy\" src=\"/Quizzes/Image/{FileId:N}\" /> тук</p>", html);
        Assert.Contains("alt=\"Изображение 2\"", html);
        Assert.DoesNotContain("[[img:", html);
    }

    [Fact]
    public void Html_MarkerWithoutPicture_IsDropped()
    {
        var html = Render(Html().QuestionText(Question("а [[img:3]] б")));

        Assert.DoesNotContain("[[img:", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void Html_Compact_MarksTheBlock()
    {
        var html = Render(Html().QuestionText(Question("Текст"), compact: true));

        Assert.StartsWith("<div class=\"sl-markdown sl-question-md is-compact\">", html);
    }

    [Fact]
    public void Html_PlainText_IsUnchanged()
    {
        var html = Render(Html().QuestionText(Question("**Кое**", format: TextFormat.Plain)));

        Assert.Equal("**Кое**", html);
    }
}
