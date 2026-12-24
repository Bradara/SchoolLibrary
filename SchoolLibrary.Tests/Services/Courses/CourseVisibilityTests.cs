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

        Assert.Equal((!topicHidden, shown), (CourseVisibility.IsShown(topic), CourseVisibility.IsShown(item)));
        Assert.Equal(!topicHidden, await context.CourseTopics.AnyAsync(CourseVisibility.ShownTopic()));
        Assert.Equal(shown, await context.CourseItems.AnyAsync(CourseVisibility.ShownItem()));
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
                Assert.Equal(2, sql.Split("\"IsHidden\"").Length - 1);
            }
        }
    }
}
