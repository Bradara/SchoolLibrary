using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>
/// Practices in a course: its members' runs are kept in their profile and shown as progress on the course page;
/// a guest of a public course practises without anything stored; a practice of the catalog shows only once published.
/// </summary>
public class CoursePracticeTests : IDisposable
{
    private const string Owner = "owner";
    private const string Student = "student";
    private const string Pending = "pending";
    private const string Visitor = "visitor";
    private const string Other = "other-teacher";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly QuizService _quizzes;
    private readonly PracticeService _practice;

    public CoursePracticeTests()
    {
        _quizzes = new QuizService(_context, new QuizItemService(_context));
        _practice = new PracticeService(_context, new QuizItemService(_context));
    }

    public void Dispose() => _context.Dispose();

    private (Course Course, CourseTopic Topic) AddCourse(CourseAccess access = CourseAccess.Private)
    {
        var course = new Course { Title = "Математика 5", Access = access, OwnerId = Owner, CreatedOn = DateTime.UtcNow };
        course.Members.Add(new CourseMember { UserId = Student, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        course.Members.Add(new CourseMember { UserId = Pending, Role = CourseRole.Student, Status = CourseMemberStatus.Pending, JoinedOn = DateTime.UtcNow });
        var topic = new CourseTopic { Course = course, Title = "Дроби", Order = 1 };
        _context.CourseTopics.Add(topic);
        _context.SaveChanges();
        return (course, topic);
    }

    // A practice with two questions (the first option right), in the course or of the catalog, put in the topic
    private async Task<Quiz> AddPracticeAsync(CourseTopic topic, int? courseId, string owner = Owner, bool published = true)
    {
        var quiz = (await _quizzes.CreateAsync(new QuizInput("Дроби — упражнение", null, QuizMode.Practice, null), owner)).Value!;
        await _quizzes.AddQuestionAsync(quiz.Id, new QuestionInput("1/2 + 1/2?", new[] { "1", "2" }, 0), owner, false);
        await _quizzes.AddQuestionAsync(quiz.Id, new QuestionInput("1/4 от 8?", new[] { "2", "4" }, 0), owner, false);
        if (published)
        {
            await _quizzes.SetPublishedAsync(quiz.Id, true, owner, false);
        }

        var tracked = await _context.Quizzes.SingleAsync(q => q.Id == quiz.Id);
        tracked.CourseId = courseId;
        _context.CourseItems.Add(new CourseItem { TopicId = topic.Id, QuizId = quiz.Id, Order = 1 });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        return tracked;
    }

    private async Task<PracticeRun> StartAsync(int quizId, string user = Student)
    {
        _context.ChangeTracker.Clear();
        return (await _practice.GetOrStartAsync(quizId, user)).Value!;
    }

    // Answers every question: the first <paramref name="right"/> right, the rest wrong
    private static Dictionary<int, SubmittedAnswer> Answers(PracticeRun run, int right) =>
        run.Questions.Select((q, i) => (q, i)).ToDictionary(x => x.q.Id, x => SubmittedAnswer.Choice(
            x.i < right ? x.q.Options.Single(o => o.IsCorrect).Id : x.q.Options.First(o => !o.IsCorrect).Id));

    [Fact]
    public async Task AMember_PractisesInTheProfile_AndTheProgressShows()
    {
        var (course, topic) = AddCourse();
        var quiz = await AddPracticeAsync(topic, course.Id);

        var run = await StartAsync(quiz.Id);
        await _practice.SaveAsync(run.SessionId, Student, Answers(run, 1));
        var started = (await _practice.GetProgressAsync(Student, new[] { quiz.Id }))[quiz.Id];

        Assert.True(started.InProgress);
        Assert.Null(started.LastPercent);

        await _practice.SubmitAsync(run.SessionId, Student, Answers(run, 1));
        await _practice.RestartAsync(quiz.Id, Student);
        var again = await StartAsync(quiz.Id);
        await _practice.SubmitAsync(again.SessionId, Student, Answers(again, 2));
        await _practice.RestartAsync(quiz.Id, Student);
        var third = await StartAsync(quiz.Id);
        await _practice.SubmitAsync(third.SessionId, Student, Answers(third, 0));

        var progress = (await _practice.GetProgressAsync(Student, new[] { quiz.Id }))[quiz.Id];
        Assert.Equal((false, (int?)0, (int?)100, 3), (progress.InProgress, progress.LastPercent, progress.BestPercent, progress.Runs));
    }

    [Fact]
    public async Task Progress_IsOnlyTheStudentsOwn_AndLeavesOutWhatWasNotPractised()
    {
        var (course, topic) = AddCourse(CourseAccess.Public);
        var practised = await AddPracticeAsync(topic, course.Id);
        var untouched = await AddPracticeAsync(topic, course.Id);
        var run = await StartAsync(practised.Id, Visitor);
        await _practice.SubmitAsync(run.SessionId, Visitor, Answers(run, 2));

        Assert.Empty(await _practice.GetProgressAsync(Student, new[] { practised.Id, untouched.Id }));
        Assert.Equal(new[] { practised.Id }, (await _practice.GetProgressAsync(Visitor, new[] { practised.Id, untouched.Id })).Keys);
        Assert.Empty(await _practice.GetProgressAsync(Visitor, Array.Empty<int>()));
    }

    [Fact]
    public async Task OnlyOpenedRuns_AreNotProgress_AndRunsOfOnlyTheHardQuestionsAreNotResults()
    {
        var (course, topic) = AddCourse();
        var quiz = await AddPracticeAsync(topic, course.Id);
        var opened = await StartAsync(quiz.Id);

        Assert.Empty(await _practice.GetProgressAsync(Student, new[] { quiz.Id }));

        await _practice.SubmitAsync(opened.SessionId, Student, Answers(opened, 1));
        await _practice.RestartAsync(quiz.Id, Student, PracticeKind.HardOnly);
        var hard = await StartAsync(quiz.Id);
        await _practice.SubmitAsync(hard.SessionId, Student, Answers(hard, 1));

        Assert.Equal(50, (await _practice.GetProgressAsync(Student, new[] { quiz.Id }))[quiz.Id].LastPercent);
    }

    [Fact]
    public async Task APendingStudent_AndAStranger_CannotPractise_AVisitorOfAPublicCourseCan()
    {
        var (course, topic) = AddCourse();
        var quiz = await AddPracticeAsync(topic, course.Id);
        var (open, openTopic) = AddCourse(CourseAccess.Public);
        var publicQuiz = await AddPracticeAsync(openTopic, open.Id);

        Assert.Equal(ServiceError.NotFound, (await _practice.GetOrStartAsync(quiz.Id, Pending)).Error);
        Assert.Equal(ServiceError.NotFound, (await _practice.GetOrStartAsync(quiz.Id, Visitor)).Error);
        Assert.True((await _practice.GetOrStartAsync(publicQuiz.Id, Visitor)).Succeeded);
    }

    [Fact]
    public async Task AGuest_PractisesAPublicCourse_WithNothingStored_ButNotAPrivateOne()
    {
        var (course, topic) = AddCourse();
        var privateQuiz = await AddPracticeAsync(topic, course.Id);
        var (open, openTopic) = AddCourse(CourseAccess.Public);
        var publicQuiz = await AddPracticeAsync(openTopic, open.Id);

        var set = await _quizzes.GetPracticeSetAsync(publicQuiz.Id, seed: 7, viewer: ResourceViewer.Anonymous);
        var graded = await _quizzes.GradePracticeAsync(publicQuiz.Id, set.Value!.Questions.Select(q => q.Id).ToList(),
            new Dictionary<int, SubmittedAnswer>(), viewer: ResourceViewer.Anonymous);

        Assert.True(set.Succeeded);
        Assert.True(graded.Succeeded);
        Assert.Empty(_context.PracticeSessions);
        Assert.Equal(ServiceError.NotFound, (await _quizzes.GetPracticeSetAsync(privateQuiz.Id, viewer: ResourceViewer.Anonymous)).Error);
    }

    [Fact]
    public async Task AHiddenPractice_ClosesTheRun_AndItsResultsStayListed()
    {
        var (course, topic) = AddCourse();
        var quiz = await AddPracticeAsync(topic, course.Id);
        var run = await StartAsync(quiz.Id);
        await _practice.SubmitAsync(run.SessionId, Student, Answers(run, 2));
        var item = await _context.CourseItems.SingleAsync();
        item.IsHidden = true;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        Assert.Equal(ServiceError.NotFound, (await _practice.GetOrStartAsync(quiz.Id, Student)).Error);
        Assert.Equal(ServiceError.NotFound, (await _practice.RestartAsync(quiz.Id, Student)).Error);
        var own = Assert.Single((await _practice.GetOwnAsync(Student, 1)).Items);
        Assert.False(own.IsOpen);
        Assert.Equal(100, own.Last!.Percent);
    }

    [Fact]
    public async Task AStudentWhoLeftTheCourse_NoLongerOpensItsPractice()
    {
        var (course, topic) = AddCourse();
        var quiz = await AddPracticeAsync(topic, course.Id);
        var run = await StartAsync(quiz.Id);
        await _practice.SaveAsync(run.SessionId, Student, Answers(run, 1));
        _context.CourseMembers.Remove(await _context.CourseMembers.SingleAsync(m => m.UserId == Student));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        Assert.Equal(ServiceError.NotFound, (await _practice.SaveAsync(run.SessionId, Student, Answers(run, 2))).Error);
        Assert.Equal(ServiceError.NotFound, (await _practice.GetOrStartAsync(quiz.Id, Student)).Error);
        Assert.False(Assert.Single((await _practice.GetOwnAsync(Student, 1)).Items).IsOpen);
    }

    [Fact]
    public async Task ACatalogPractice_InTheCourse_IsForStudentsOnlyOncePublished()
    {
        var (course, topic) = AddCourse();
        var quiz = await AddPracticeAsync(topic, courseId: null, owner: Other, published: false);
        var courses = new CourseService(_context);
        var student = TestViewers.Student(Student);

        Assert.Empty((await courses.GetAsync(course.Id, student))!.Topics.Single().Items);
        Assert.Equal(ServiceError.NotFound, (await _practice.GetOrStartAsync(quiz.Id, Student)).Error);

        await _quizzes.SetPublishedAsync(quiz.Id, true, Other, false);
        _context.ChangeTracker.Clear();

        var item = Assert.Single((await courses.GetAsync(course.Id, student))!.Topics.Single().Items);
        Assert.Equal(CourseItemKind.Quiz, item.Kind);
        Assert.True((await _practice.GetOrStartAsync(quiz.Id, Student)).Succeeded);
    }
}
