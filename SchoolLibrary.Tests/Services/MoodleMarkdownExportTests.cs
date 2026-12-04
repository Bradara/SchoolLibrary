using System.Text;
using System.Xml.Linq;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>Questions written in Markdown in the Moodle XML export, and back through the import.</summary>
public class MoodleMarkdownExportTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 8, 7 };
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2 };

    private static QuestionImage Image(int number, string key, string fileName) => new()
    {
        Number = number, StorageKey = key, FileName = fileName, ContentType = "image/png", SizeBytes = 8
    };

    private static Question Markdown(string text, QuestionType type = QuestionType.SingleChoice, params QuestionImage[] images) => new()
    {
        Text = text,
        TextFormat = TextFormat.Markdown,
        Type = type,
        Points = 1,
        Options = type == QuestionType.Description
            ? new List<AnswerOption>()
            : new List<AnswerOption> { new() { Text = "Да", Fraction = 100, Order = 0 }, new() { Text = "Не", Order = 1 } },
        Images = images.ToList()
    };

    private static XElement Element(string xml) =>
        XDocument.Parse(xml).Descendants("question").First(q => (string?)q.Attribute("type") != "category");

    private static string Text(string xml) => Element(xml).Element("questiontext")!.Element("text")!.Value;

    [Fact]
    public void Write_RendersHtml_WithFormulasForMathJax()
    {
        var xml = MoodleXmlWriter.Write(new[] { Markdown("Колко е **сборът** $\\frac{1}{2}$?") });

        var text = Text(xml);
        Assert.Contains("<strong>сборът</strong>", text);
        Assert.Contains("\\(\\frac{1}{2}\\)", text);
        Assert.DoesNotContain("**", text[..text.IndexOf("<!--", StringComparison.Ordinal)]);
        Assert.Equal("html", (string?)Element(xml).Element("questiontext")!.Attribute("format"));
    }

    [Fact]
    public void Write_NameIsTheTextWithoutFormattingMarks()
    {
        var xml = MoodleXmlWriter.Write(new[] { Markdown("## Кое е **вярно**?") });

        Assert.Equal("Кое е вярно?", Element(xml).Element("name")!.Element("text")!.Value);
    }

    [Fact]
    public void Write_PlainQuestion_HasNoMarkdownComment()
    {
        var question = Markdown("Текст **с** звезди");
        question.TextFormat = TextFormat.Plain;

        var text = Text(MoodleXmlWriter.Write(new[] { question }));

        Assert.Equal("<p>Текст **с** звезди</p>", text);
    }

    [Fact]
    public void Write_Graph_BecomesSvgFile()
    {
        var xml = MoodleXmlWriter.Write(new[] { Markdown("Графиката:\n\n```graph\nзаглавие: Парабола\ny = x^2\nx: -3..3\n```") });

        var text = Text(xml);
        Assert.DoesNotContain("<svg", text);
        Assert.Contains("<p><strong>Парабола</strong></p>", text);
        Assert.Contains("<img src=\"@@PLUGINFILE@@/sl-figure-1.svg\"", text);
        Assert.Contains("<span style=\"color:#2563eb\"", text);

        var file = Assert.Single(Element(xml).Element("questiontext")!.Elements("file"));
        Assert.Equal("sl-figure-1.svg", (string?)file.Attribute("name"));
        var svg = XDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(file.Value)));
        Assert.Equal("{http://www.w3.org/2000/svg}svg", svg.Root!.Name.ToString());
        Assert.Equal("600", (string?)svg.Root.Attribute("width"));
        Assert.NotEmpty(svg.Root.Elements("{http://www.w3.org/2000/svg}style"));
    }

    [Fact]
    public void Write_Geometry_BecomesSvgFile()
    {
        var xml = MoodleXmlWriter.Write(new[] { Markdown("```geometry\nA = (0; 0)\nB = (4; 0)\nC = (0; 3)\nтриъгълник: ABC\n```") });

        var file = Assert.Single(Element(xml).Element("questiontext")!.Elements("file"));
        var svg = XDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(file.Value)));
        Assert.Contains("sl-geometry-svg", (string?)svg.Root!.Attribute("class"));
        Assert.Null(svg.Root.Attribute("style"));
    }

    [Fact]
    public void RoundTrip_KeepsTheMarkdown()
    {
        const string source = "Колко е **сборът**?\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n$$x^2$$\n\n```graph\ny = x\n```";

        var parsed = MoodleXmlParser.Parse(MoodleXmlWriter.Write(new[] { Markdown(source) }));

        Assert.Empty(parsed.Errors);
        var question = Assert.Single(parsed.Questions);
        Assert.Equal(TextFormat.Markdown, question.Format);
        Assert.Equal(source, question.Text);
        Assert.Null(question.Images);
    }

    [Fact]
    public void RoundTrip_Description_KeepsTheMarkdown()
    {
        var parsed = MoodleXmlParser.Parse(MoodleXmlWriter.Write(new[] { Markdown("# Част 1\n\n*Прочетете*", QuestionType.Description) }));

        var question = Assert.Single(parsed.Questions);
        Assert.Equal(QuestionType.Description, question.Type);
        Assert.Equal(TextFormat.Markdown, question.Format);
        Assert.Equal("# Част 1\n\n*Прочетете*", question.Text);
    }

    [Fact]
    public void RoundTrip_PicturesAreNumberedAsTheyComeBack()
    {
        // Picture 2 comes first in the text and picture 1 is not placed: they come back as 1 and 2
        var question = Markdown("Виж **това**: [[img:2]]", QuestionType.SingleChoice,
            Image(1, "questions/a.png", "a.png"), Image(2, "questions/b.jpg", "b.jpg"));

        var xml = MoodleXmlWriter.Write(new[] { question },
            new Dictionary<string, byte[]> { ["questions/a.png"] = Png, ["questions/b.jpg"] = Jpeg });
        var parsed = MoodleXmlParser.Parse(xml);

        Assert.Empty(parsed.Errors);
        var imported = Assert.Single(parsed.Questions);
        Assert.Equal("Виж **това**: [[img:1]]", imported.Text);
        Assert.Equal(new[] { "b.jpg", "a.png" }, imported.Images!.Select(i => i.FileName));
    }

    [Fact]
    public void RoundTrip_PictureWithoutBytes_LosesItsMarker()
    {
        var question = Markdown("Виж [[img:1]] тук", QuestionType.SingleChoice, Image(1, "questions/missing.png", "a.png"));

        var parsed = MoodleXmlParser.Parse(MoodleXmlWriter.Write(new[] { question }));

        Assert.Equal("Виж  тук", Assert.Single(parsed.Questions).Text);
    }

    [Fact]
    public void Import_TextEditedInMoodle_ComesBackAsPlainText()
    {
        var xml = MoodleXmlWriter.Write(new[] { Markdown("Колко е **сборът**?") })
            .Replace("<strong>сборът</strong>", "<strong>сборът на числата</strong>");

        var question = Assert.Single(MoodleXmlParser.Parse(xml).Questions);

        Assert.Equal(TextFormat.Plain, question.Format);
        Assert.Equal("Колко е сборът на числата?", question.Text);
    }

    [Fact]
    public void Import_EditedGraph_ReportsTheSkippedPicture()
    {
        var xml = MoodleXmlWriter.Write(new[] { Markdown("Текст\n\n```graph\ny = x\n```") }).Replace("<p>Текст</p>", "<p>Друг текст</p>");

        var parsed = MoodleXmlParser.Parse(xml);

        Assert.Equal(TextFormat.Plain, Assert.Single(parsed.Questions).Format);
        Assert.Contains(parsed.Errors, e => e.Contains("sl-figure-1.svg"));
    }

    [Fact]
    public void RoundTrip_CodeQuestion_KeepsTheStatementAsMarkdown()
    {
        var question = new Question
        {
            Text = "Сбор",
            Statement = "Прочетете **две** числа и изведете $a + b$.",
            TextFormat = TextFormat.Markdown,
            Type = QuestionType.Code,
            CodeLanguage = SchoolLibrary.Services.CodeRunning.CodeLanguages.Python,
            Points = 1,
            TestCases = { new CodeTestCase { Stdin = "1\n2", Expected = "3", Weight = 1 } }
        };

        var parsed = MoodleXmlParser.Parse(MoodleXmlWriter.Write(new[] { question }));

        var imported = Assert.Single(parsed.Questions);
        Assert.Equal("Сбор", imported.Text);
        Assert.Equal(TextFormat.Markdown, imported.Format);
        Assert.Equal(question.Statement, imported.Code!.Statement);
    }

    [Fact]
    public void Import_MoodleMarkdownFormat_IsMarkdown()
    {
        const string xml = """
            <quiz><question type="truefalse"><name><text>q</text></name>
            <questiontext format="markdown"><text>Числото *пи* е ирационално.</text></questiontext>
            <answer fraction="100"><text>true</text></answer><answer fraction="0"><text>false</text></answer>
            </question></quiz>
            """;

        var question = Assert.Single(MoodleXmlParser.Parse(xml).Questions);

        Assert.Equal(TextFormat.Markdown, question.Format);
        Assert.Equal("Числото *пи* е ирационално.", question.Text);
    }

    [Fact]
    public void Import_MoodleMarkdownWithHtml_StaysPlain()
    {
        const string xml = """
            <quiz><question type="truefalse"><name><text>q</text></name>
            <questiontext format="markdown"><text>Числото &lt;b&gt;пи&lt;/b&gt;</text></questiontext>
            <answer fraction="100"><text>true</text></answer><answer fraction="0"><text>false</text></answer>
            </question></quiz>
            """;

        Assert.Equal(TextFormat.Plain, Assert.Single(MoodleXmlParser.Parse(xml).Questions).Format);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<p>без коментар</p>")]
    [InlineData("<p>x</p><!--sl-markdown:v1:00000000000000000000000000000000:eA==-->")]
    public void ReadSource_WithoutValidComment_IsNull(string? text)
    {
        Assert.Null(MoodleMarkdown.ReadSource(text));
    }

    [Fact]
    public void ReadSource_IgnoresSpacesMoodleTrims()
    {
        var comment = MoodleMarkdown.SourceComment("<p>x</p>", "**x**");

        Assert.Equal("**x**", MoodleMarkdown.ReadSource("  <p>x</p>\n" + comment + "\n"));
    }
}
