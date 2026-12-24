using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The contents of a course beside its pages: when there are any, what is current and what the hints say.</summary>
public class CourseContentsTests
{
    private static readonly CourseGroupView Group = new(3, "Група А");
    private static readonly CourseItemView Video = new(101, CourseItemKind.Resource, 10, "Видео", "i", "Видео", null);
    private static readonly CourseItemView Practice = new(102, CourseItemKind.Quiz, 20, "Упражнение", "i", "Упражнение", null);

    private static CourseTopicView Topic(int id, bool announcements = false, params CourseItemView[] items) =>
        new(id, announcements ? 0 : id, "Тема", null, false, items, announcements);

    private static CourseView Course(bool contentVisible, params CourseTopicView[] topics) =>
        new(7, "Математика", null, CourseAccess.Private, CourseViewerRole.Student, "Учител", null, new List<string>(),
            new List<string>(), false, false, contentVisible, false, false, false, false, topics);

    [Fact]
    public void For_OnlyWhenThereIsSomethingToChoose()
    {
        Assert.NotNull(CourseContentsModel.For(Course(true, Topic(1))));
        Assert.NotNull(CourseContentsModel.For(Course(true, Topic(1, true, Video))));

        Assert.Null(CourseContentsModel.For(Course(false, Topic(1, false, Video))));   // the content is closed for the viewer
        Assert.Null(CourseContentsModel.For(Course(true)));
        Assert.Null(CourseContentsModel.For(Course(true, Topic(1, true))));            // only the empty announcements
        Assert.Null(CourseContentsModel.For(null));                                    // the page is not opened from a course
    }

    [Fact]
    public void For_AnItemOfTheCourse_MarksItAndItsTopic()
    {
        var other = Topic(2);
        var topic = Topic(1, false, Video, Practice);
        var contents = CourseContentsModel.For(CoursePathBarModel.ForItem(Course(true, topic, other), 102, CourseItemKind.Quiz, 20));

        Assert.NotNull(contents);
        Assert.True(contents.IsCurrent(topic));
        Assert.False(contents.IsCurrent(other));
        Assert.True(contents.IsCurrent(Practice));
        Assert.False(contents.IsCurrent(Video));
    }

    [Fact]
    public void For_TheCoursePage_MarksNothing()
    {
        var topic = Topic(1, false, Video);
        var contents = CourseContentsModel.For(Course(true, topic))!;

        Assert.False(contents.IsCurrent(topic));
        Assert.False(contents.IsCurrent(Video));
    }

    [Fact]
    public void Hint_SaysWhyAnItemIsPale()
    {
        var exam = new CourseItemView(1, CourseItemKind.Exam, 5, "Изпит", "i", "Изпит", null, IsClosed: true, ClassName: "5а");

        Assert.Equal("Видео", CourseContentsModel.Hint(Video));
        Assert.Equal("Изпит · 5а · приключил", CourseContentsModel.Hint(exam));
        Assert.Equal("Видео · скрито за учениците · само за Група А",
            CourseContentsModel.Hint(Video with { IsHidden = true, Groups = new[] { Group } }));
        Assert.StartsWith("Видео · показва се от ", CourseContentsModel.Hint(Video with { ShownFrom = DateTime.UtcNow.AddDays(1) }));
        Assert.Equal("Вече не е достъпен", CourseContentsModel.Hint(Video with { IsAvailable = false }));
    }

    [Fact]
    public void Hint_OfATopic_OnlyWhenNotEverybodySeesIt()
    {
        Assert.Null(CourseContentsModel.Hint(Topic(1)));
        Assert.Equal("скрито за учениците", CourseContentsModel.Hint(Topic(1) with { IsHidden = true }));
        Assert.Equal("само за Група А", CourseContentsModel.Hint(Topic(1) with { Groups = new[] { Group } }));
    }

    [Fact]
    public void IsMuted_WhatTheStudentsCannotOpenNow()
    {
        Assert.False(CourseContentsModel.IsMuted(Video));
        Assert.False(CourseContentsModel.IsMuted(Video with { Groups = new[] { Group } }));
        Assert.True(CourseContentsModel.IsMuted(Video with { IsHidden = true }));
        Assert.True(CourseContentsModel.IsMuted(Video with { ShownFrom = DateTime.UtcNow.AddDays(1) }));
        Assert.True(CourseContentsModel.IsMuted(Video with { IsClosed = true }));
        Assert.True(CourseContentsModel.IsMuted(Video with { NotForStudents = true }));
        Assert.True(CourseContentsModel.IsMuted(Video with { IsAvailable = false }));
    }
}
