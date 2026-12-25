using SchoolLibrary.Data.Models;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>Which picture a course item gets, and that it stays the same.</summary>
public class ItemThumbTests
{
    private static CourseTopicView Topic(int number, bool announcements = false) =>
        new(number + 10, number, "Тема", null, false, [], announcements);

    private static CourseItemView Item(CourseItemKind kind, ResourceMediaType? media = null, bool available = true, string? cover = null) =>
        new(1, kind, 7, "Дроби", "bi-globe2", "Страница", null, IsAvailable: available, Media: media, CoverVersion: cover);

    [Theory]
    [InlineData(ResourceMediaType.Page, ThumbDrawing.Page)]
    [InlineData(ResourceMediaType.Video, ThumbDrawing.Video)]
    [InlineData(ResourceMediaType.Interactive, ThumbDrawing.Interactive)]
    [InlineData(ResourceMediaType.Pdf, ThumbDrawing.Pdf)]
    [InlineData(ResourceMediaType.Epub, ThumbDrawing.Book)]
    [InlineData(ResourceMediaType.Markdown, ThumbDrawing.Text)]
    [InlineData(ResourceMediaType.Document, ThumbDrawing.Document)]
    public void Resource_IsDrawnByItsMedia(ResourceMediaType media, ThumbDrawing expected) =>
        Assert.Equal(expected, ItemThumb.For(Item(CourseItemKind.Resource, media), Topic(1)).Drawing);

    [Fact]
    public void EveryMediaType_ExceptAPage_HasItsOwnDrawing()
    {
        var drawings = Enum.GetValues<ResourceMediaType>()
            .Select(m => ItemThumb.For(Item(CourseItemKind.Resource, m), Topic(1)).Drawing).ToList();

        Assert.Equal(drawings.Count, drawings.Distinct().Count());
    }

    [Theory]
    [InlineData(CourseItemKind.Quiz, ThumbDrawing.Practice)]
    [InlineData(CourseItemKind.Exam, ThumbDrawing.Exam)]
    [InlineData(CourseItemKind.Assignment, ThumbDrawing.Assignment)]
    public void OtherItems_AreDrawnByTheirKind(CourseItemKind kind, ThumbDrawing expected) =>
        Assert.Equal(expected, ItemThumb.For(Item(kind), Topic(1)).Drawing);

    [Fact]
    public void Cover_IsUsed_ButNotOfSomethingUnavailable()
    {
        Assert.Equal("abc", ItemThumb.For(Item(CourseItemKind.Resource, ResourceMediaType.Pdf, cover: "abc"), Topic(1)).CoverVersion);

        var gone = ItemThumb.For(Item(CourseItemKind.Resource, ResourceMediaType.Pdf, available: false, cover: "abc"), Topic(1));
        Assert.Equal(ThumbDrawing.Unavailable, gone.Drawing);
        Assert.Null(gone.CoverVersion);
    }

    [Fact]
    public void TopicColors_AreAllowedOnes_AndNeighborsDiffer()
    {
        var colors = Enumerable.Range(1, 40).Select(n => ItemThumb.TopicColor(Topic(n))).ToList();

        Assert.All(colors, c => Assert.True(SubjectAppearance.IsValidColor(c)));
        Assert.All(colors.Zip(colors.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        Assert.DoesNotContain(SubjectAppearance.DefaultColor, colors);
        Assert.Equal(SubjectAppearance.DefaultColor, ItemThumb.TopicColor(Topic(0, announcements: true)));
    }

    [Fact]
    public void Vary_StaysInTheRange_AndDependsOnlyOnTheTitleAndThePart()
    {
        var one = new ItemThumb(ThumbDrawing.Page, "#2f6fed", "Дроби", 1);
        var same = new ItemThumb(ThumbDrawing.Video, "#e03131", "Дроби", 2);
        var parts = Enumerable.Range(0, 200).Select(p => one.Vary(p, 10, 30)).ToList();

        Assert.All(parts, v => Assert.InRange(v, 10, 30));
        Assert.True(parts.Distinct().Count() > 10);
        Assert.Equal(parts, Enumerable.Range(0, 200).Select(p => same.Vary(p, 10, 30)));

        // A fixed value: the picture must not change after a restart of the site
        Assert.Equal(FNV("Дроби", 1, 0, 1000), one.Vary(1, 0, 1000));
    }

    [Fact]
    public void TopicArt_NeighborsDiffer_AndOnlyNearPointsAreJoined()
    {
        var arts = Enumerable.Range(0, 20).Select(n => TopicArt.For(Topic(n))).ToList();
        Assert.All(arts, a => Assert.InRange(a.Pattern, 0, TopicArt.Patterns - 1));
        Assert.All(arts.Zip(arts.Skip(1)), pair => Assert.NotEqual(pair.First.Pattern, pair.Second.Pattern));

        Assert.Equal(arts[3].Points(), TopicArt.For(Topic(3)).Points());
        Assert.Equal(new[] { ((0, 0), (100, 0)) }, TopicArt.Lines(new[] { (0, 0), (100, 0), (300, 0) }));
    }

    private static int FNV(string text, int part, int min, int max)
    {
        ulong hash = 2166136261;
        foreach (var value in text.Select(c => (ulong)c).Append((ulong)part))
        {
            hash = (hash ^ value) * 16777619 % 4294967296;
        }

        hash ^= hash / 32768;
        return min + (int)(hash % (ulong)(max - min + 1));
    }

    [Theory]
    [InlineData("#ff0000", 120, "#00ff00")]
    [InlineData("#ff0000", -120, "#0000ff")]
    [InlineData("#2f6fed", 0, "#2f6fed")]
    [InlineData("#2f6fed", 360, "#2f6fed")]
    [InlineData("#808080", 40, "#808080")]
    public void TurnHue_KeepsTheLightness(string color, int degrees, string expected) =>
        Assert.Equal(expected, ItemThumb.TurnHue(color, degrees));

    [Fact]
    public void APictureFromAnotherSite_BringsItsCredit_AndIsNotShownWhereThereIsNoRoomForIt()
    {
        var resource = new Resource { Title = "Спарта", PictureKey = "pictures/a1.jpg" };
        Assert.Equal("a1", ItemThumb.For(resource, "#2f6fed").WithoutCredit.CoverVersion);

        resource.PictureCredit = new PictureCredit("Ана", "CC BY 4.0", null, "https://commons.wikimedia.org/wiki/File:A.jpg");
        var thumb = ItemThumb.For(resource, "#2f6fed");

        Assert.Equal(("a1", "Картинка: Ана, CC BY 4.0"), (thumb.CoverVersion, thumb.Credit!.Text));
        Assert.Equal((null, null), (thumb.WithoutCredit.CoverVersion, thumb.WithoutCredit.Credit));
    }

    [Fact]
    public void Resources_OfOneSubject_DifferInColor_AndStayTheSameEveryTime()
    {
        static string ColorOf(string title) =>
            ItemThumb.For(new Resource { Title = title, Url = "https://youtu.be/x" }, "#2f6fed").Color;

        var colors = Enumerable.Range(1, 12).Select(i => ColorOf($"Урок {i}")).ToList();

        Assert.True(colors.Distinct().Count() > 6);
        Assert.Equal(ColorOf("Урок 1"), colors[0]);
    }
}
