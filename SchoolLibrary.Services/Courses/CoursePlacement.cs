using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// Puts a resource, quiz or exam made "in the course" into a topic: it becomes the course's own content and an item at
/// the end of the topic, saved together with it. Used by the services that create resources and quizzes.
/// </summary>
internal static class CoursePlacement
{
    public const string TopicNotFound = "Темата не е намерена.";

    /// <summary>
    /// The topic, when <paramref name="userId"/> may edit the course's content now: not found when the course is
    /// not seen (not revealed), forbidden for a student, a conflict when archived, invalid when the topic is full.
    /// </summary>
    public static async Task<ServiceResult<CourseTopic>> FindTopicAsync(
        ApplicationDbContext context, int topicId, string? userId, CancellationToken cancellationToken = default)
    {
        var topic = await context.CourseTopics
            .Include(t => t.Course)
            .FirstOrDefaultAsync(t => t.Id == topicId, cancellationToken);
        if (topic == null)
        {
            return ServiceResult<CourseTopic>.Failure(ServiceError.NotFound, TopicNotFound);
        }

        var checkedCourse = await CourseChecks.CheckAsync(context, topic.Course, PracticeAccess.ForUser(userId),
            CourseRights.EditsContent, allowArchived: false, topic);
        if (!checkedCourse.Succeeded)
        {
            return checkedCourse;
        }

        var count = await context.CourseItems.CountAsync(i => i.TopicId == topicId, cancellationToken);
        return count >= CourseItem.MaxPerTopic
            ? ServiceResult<CourseTopic>.Failure(ServiceError.Invalid,
                $"Темата може да има до {CourseItem.MaxPerTopic} елемента.")
            : checkedCourse;
    }

    /// <summary>Makes the resource the course's own and adds it at the end of the topic (saved by the caller).</summary>
    public static async Task PlaceAsync(ApplicationDbContext context, CourseTopic topic, Resource resource,
        CancellationToken cancellationToken = default)
    {
        resource.CourseId = topic.CourseId;
        // The course decides who sees it; the catalog audience does not apply
        resource.Audience = ResourceAudience.Everyone;
        context.CourseItems.Add(new CourseItem { Topic = topic, Resource = resource, Order = await NextOrderAsync(context, topic, cancellationToken) });
    }

    /// <summary>Makes the quiz the course's own and adds it at the end of the topic (saved by the caller).</summary>
    public static async Task PlaceAsync(ApplicationDbContext context, CourseTopic topic, Quiz quiz,
        CancellationToken cancellationToken = default)
    {
        quiz.CourseId = topic.CourseId;
        context.CourseItems.Add(new CourseItem { Topic = topic, Quiz = quiz, Order = await NextOrderAsync(context, topic, cancellationToken) });
    }

    /// <summary>Adds the course exam at the end of the topic (saved by the caller).</summary>
    public static async Task PlaceAsync(ApplicationDbContext context, CourseTopic topic, ExamAssignment exam,
        CancellationToken cancellationToken = default)
    {
        context.CourseItems.Add(new CourseItem { Topic = topic, ExamAssignment = exam, Order = await NextOrderAsync(context, topic, cancellationToken) });
    }

    /// <summary>Adds the assignment at the end of the topic (saved by the caller).</summary>
    public static async Task PlaceAsync(ApplicationDbContext context, CourseTopic topic, Assignment assignment,
        CancellationToken cancellationToken = default)
    {
        context.CourseItems.Add(new CourseItem { Topic = topic, Assignment = assignment, Order = await NextOrderAsync(context, topic, cancellationToken) });
    }

    private static async Task<int> NextOrderAsync(ApplicationDbContext context, CourseTopic topic, CancellationToken cancellationToken) =>
        (await context.CourseItems.Where(i => i.TopicId == topic.Id).MaxAsync(i => (int?)i.Order, cancellationToken) ?? 0) + 1;
}
