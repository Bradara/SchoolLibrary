using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

public class CourseVisibilityTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public async Task AnItemIsShown_WhenNeitherItNorItsTopicIsHidden_InSqlAndInMemory(bool topicHidden, bool itemHidden, bool shown)
    {
        var context = TestDbContextFactory.Create();
        var item = new CourseItem { Order = 1, IsHidden = itemHidden };
        var topic = new CourseTopic { Title = "Тема", Order = 1, IsHidden = topicHidden, Items = { item } };
        context.Courses.Add(new Course { Title = "Курс", CreatedOn = DateTime.UtcNow, Topics = { topic } });
        context.SaveChanges();

        Assert.Equal((!topicHidden, shown), (CourseVisibility.IsShown(topic, null), CourseVisibility.IsShown(item, null)));
        Assert.Equal(!topicHidden, await context.CourseTopics.AnyAsync(CourseVisibility.ShownTopic(null)));
        Assert.Equal(shown, await context.CourseItems.AnyAsync(CourseVisibility.ShownItem(null)));
    }

    [Theory]
    [InlineData(null, null, true, true)]
    [InlineData(-1, -1, true, true)]
    [InlineData(1, null, false, false)]
    [InlineData(null, 1, true, false)]
    [InlineData(1, -1, false, false)]
    public async Task WhatHasATime_IsShownWhenItComes_InSqlAndInMemory(int? topicMinutes, int? itemMinutes, bool topicShown, bool itemShown)
    {
        static DateTime? After(int? minutes) => minutes == null ? null : DateTime.UtcNow.AddMinutes(minutes.Value);
        var context = TestDbContextFactory.Create();
        var item = new CourseItem { Order = 1, VisibleFrom = After(itemMinutes) };
        var topic = new CourseTopic { Title = "Тема", Order = 1, VisibleFrom = After(topicMinutes), Items = { item } };
        context.Courses.Add(new Course { Title = "Курс", CreatedOn = DateTime.UtcNow, Topics = { topic } });
        context.SaveChanges();

        Assert.Equal((topicShown, itemShown), (CourseVisibility.IsShown(topic, null), CourseVisibility.IsShown(item, null)));
        Assert.Equal(topicShown, await context.CourseTopics.AnyAsync(CourseVisibility.ShownTopic(null)));
        Assert.Equal(itemShown, await context.CourseItems.AnyAsync(CourseVisibility.ShownItem(null)));

        // Hidden wins over a time that has come
        topic.IsHidden = item.IsHidden = true;
        Assert.False(CourseVisibility.IsShown(topic, null) || CourseVisibility.IsShown(item, null));
    }

    // The other tests use the in-memory provider, which runs what a database cannot translate
    [Fact]
    public void TheQueriesOverCourseContent_AreTranslatedForPostgreSql()
    {
        using var context = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql("Host=unused").Options);

        foreach (var viewer in new[] { ResourceViewer.Anonymous, TestViewers.Student("s") })
        {
            foreach (var sql in new[]
                     {
                         context.Resources.VisibleTo(viewer).Select(r => r.Id).ToQueryString(),
                         context.Quizzes.PractisableBy(viewer).Select(q => q.Id).ToQueryString()
                     })
            {
                Assert.Contains("\"CourseTopics\"", sql);
                Assert.Contains("\"CourseItemGroups\"", sql);
                Assert.Contains("\"CourseTopicGroups\"", sql);
                Assert.Equal(2, sql.Split("\"IsHidden\"").Length - 1);
                // The time is a parameter of each query, not a constant kept with the compiled one
                Assert.Matches("\"VisibleFrom\" <= @", sql);
            }
        }
    }
}
