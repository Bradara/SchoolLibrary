using System.Text;
using System.Xml;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

public class SafeXmlTests
{
    // An entity that would read a file of the server (XXE)
    private const string ExternalEntity =
        "<?xml version=\"1.0\"?><!DOCTYPE q [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><quiz>&x;</quiz>";

    // Entities that grow tenfold at each level ("billion laughs")
    private const string NestedEntities =
        "<?xml version=\"1.0\"?><!DOCTYPE l [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\">]><quiz>&b;</quiz>";

    [Theory]
    [InlineData(ExternalEntity)]
    [InlineData(NestedEntities)]
    public void Parse_DocumentWithDtd_IsRefused(string xml)
    {
        Assert.Throws<XmlException>(() => SafeXml.Parse(xml));
    }

    [Fact]
    public void Load_DocumentWithDtd_IsRefused()
    {
        Assert.Throws<XmlException>(() => SafeXml.Load(new MemoryStream(Encoding.UTF8.GetBytes(NestedEntities))));
    }

    [Fact]
    public async Task LoadAsync_DocumentWithDtd_IsRefused()
    {
        await Assert.ThrowsAsync<XmlException>(() =>
            SafeXml.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(ExternalEntity))));
    }

    [Fact]
    public async Task LoadAsync_PlainDocument_IsRead()
    {
        var document = await SafeXml.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes("<a><b>текст</b></a>")));

        Assert.Equal("текст", document.Root!.Element("b")!.Value);
    }

    [Fact]
    public void Parse_PlainDocument_IsRead()
    {
        Assert.Equal("a", SafeXml.Parse("<a/>").Root!.Name.LocalName);
    }

    [Fact]
    public void MoodleImport_DocumentWithDtd_GivesAnErrorAndNoQuestions()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE quiz [<!ENTITY t \"Въпрос\">]>" +
            "<quiz><question type=\"truefalse\"><name><text>&t;</text></name>" +
            "<questiontext format=\"html\"><text>&t;</text></questiontext>" +
            "<answer fraction=\"100\"><text>true</text></answer><answer fraction=\"0\"><text>false</text></answer>" +
            "</question></quiz>";

        var result = MoodleXmlParser.Parse(xml);

        Assert.Empty(result.Questions);
        Assert.StartsWith("Невалиден XML", Assert.Single(result.Errors));
    }
}
