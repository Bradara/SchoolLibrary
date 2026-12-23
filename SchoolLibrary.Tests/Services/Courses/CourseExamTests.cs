using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>
/// Exams of a course: made in a topic by the course's teachers, managed by them, and taken by the course's signed-in
/// students without a code, a name or a number.
/// </summary>
public class CourseExamTests
{
    private const string Owner = "owner";
    private const string CoTeacher = "co-teacher";
    private const string Student = "student";
    private const string Pending = "pending";
    private const string Stranger = "stranger";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly QuizService _quizzes;
    private readonly ExamAssignmentService _exams;
    private readonly CourseExamService _courseExams;

    public CourseExamTests()
    {
        _quizzes = new QuizService(_context, new QuizItemService(_context));
        _exams = new ExamAssignmentService(_context);
        _courseExams = new CourseExamService(_context, new QuizItemService(_context));
        foreach (var (id, first, last) in new[]
                 {
                     (Owner, "Олга", "Учителска"), (CoTeacher, "Петър", "Колегов"), (Student, "Ива", "Петрова"),
                     (Pending, "Боян", "Чакащ"), (Stranger, "Чужд", "Учител")
                 })
        {
            _context.Users.Add(new ApplicationUser { Id = id, UserName = id + "@demo.local", Email = id + "@demo.local", FirstName = first, LastName = last });
        }

        _context.SaveChanges();
    }

    private Course AddCourse(bool archived = false)
    {
        var course = new Course
        {
            Title = "Информатика 8",
            OwnerId = Owner,
            CreatedOn = DateTime.UtcNow,
            ArchivedOn = archived ? DateTime.UtcNow : null
        };
        course.Members.Add(new CourseMember { UserId = CoTeacher, Role = CourseRole.Teacher, JoinedOn = DateTime.UtcNow });
        course.Members.Add(new CourseMember { UserId = Student, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        course.Members.Add(new CourseMember { UserId = Pending, Role = CourseRole.Student, Status = CourseMemberStatus.Pending, JoinedOn = DateTime.UtcNow });
        _context.Courses.Add(course);
        _context.SaveChanges();
        return course;
    }

    private CourseTopic AddTopic(Course course, bool hidden = false)
    {
        var topic = new CourseTopic { CourseId = course.Id, Title = "Цикли", Order = 1, IsHidden = hidden };
        _context.CourseTopics.Add(topic);
        _context.SaveChanges();
        return topic;
    }

    private async Task<Quiz> AddQuizAsync(string owner = CoTeacher, int? courseId = null)
    {
        var quiz = (await _quizzes.CreateAsync(new QuizInput("Цикли — проверка", null, QuizMode.Practice, null), owner)).Value!;
        await _quizzes.AddQuestionAsync(quiz.Id, new QuestionInput("Колко пъти?", new[] { "3", "4" }, 0), owner, false);
        await _quizzes.AddQuestionAsync(quiz.Id, new QuestionInput("Кое е цикъл?", new[] { "for", "if" }, 0), owner, false);
        if (courseId != null)
        {
            quiz.CourseId = courseId;
            await _context.SaveChangesAsync();
        }

        return quiz;
    }

    private static ExamAssignmentInput Input(Quiz quiz, CourseTopic topic, int? minutes = 20, int? scaleId = null) =>
        new(quiz.Id, null, minutes, null, GradeScaleId: scaleId, CourseTopicId: topic.Id);

    private async Task<(Course Course, CourseTopic Topic, ExamAssignment Exam)> ArrangeAsync(bool hiddenTopic = false)
    {
        var course = AddCourse();
        var topic = AddTopic(course, hiddenTopic);
        var quiz = await AddQuizAsync();
        var exam = (await _exams.CreateAsync(Input(quiz, topic), CoTeacher, false)).Value!;
        return (course, topic, exam);
    }

    // ---------- Creation ----------

    [Fact]
    public async Task Create_InATopic_MakesACourseExam_AndAnItemAtTheEndOfTheTopic()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var quiz = await AddQuizAsync();

        var result = await _exams.CreateAsync(Input(quiz, topic), CoTeacher, false);

        Assert.True(result.Succeeded, result.Message);
        var exam = await _context.ExamAssignments.SingleAsync();
        Assert.Equal(course.Id, exam.CourseId);
        Assert.Null(exam.SchoolClassId);
        Assert.True(exam.IsOpen);
        Assert.False(exam.ResultsReleased);
        var item = await _context.CourseItems.SingleAsync();
        Assert.Equal((topic.Id, exam.Id, 1), (item.TopicId, item.ExamAssignmentId!.Value, item.Order));
    }

    [Fact]
    public async Task Create_WithTheCoursesOwnQuiz_IsAllowedForEveryTeacherOfTheCourse()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var quiz = await AddQuizAsync(owner: Owner, courseId: course.Id);

        Assert.True((await _exams.CreateAsync(Input(quiz, topic), CoTeacher, false)).Succeeded);
    }

    [Fact]
    public async Task Create_IsRefused_ForAStudent_AStranger_AnAdministrator_AndAnArchivedCourse()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var quiz = await AddQuizAsync();
        var archived = AddCourse(archived: true);
        var archivedTopic = AddTopic(archived);

        Assert.Equal(ServiceError.Forbidden, (await _exams.CreateAsync(Input(quiz, topic), Student, false)).Error);
        Assert.Equal(ServiceError.NotFound, (await _exams.CreateAsync(Input(quiz, topic), Stranger, false)).Error);
        // The administrator manages exams but does not edit a course's content: a topic is placed into only by its
        // teachers (as with the course's own resources), so for anyone else the topic is not there
        Assert.Equal(ServiceError.NotFound, (await _exams.CreateAsync(Input(quiz, topic), "admin", true)).Error);
        Assert.Equal(ServiceError.Conflict, (await _exams.CreateAsync(Input(quiz, archivedTopic), CoTeacher, false)).Error);
        Assert.Empty(_context.ExamAssignments);
    }

    [Fact]
    public async Task Create_WithAnotherCoursesQuiz_OrSomeoneElsesQuiz_IsRefused()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var other = AddCourse();
        var otherCourseQuiz = await AddQuizAsync(courseId: other.Id);
        var strangersQuiz = await AddQuizAsync(owner: Stranger);

        Assert.Equal(ServiceError.Invalid, (await _exams.CreateAsync(Input(otherCourseQuiz, topic), CoTeacher, false)).Error);
        Assert.Equal(ServiceError.Forbidden, (await _exams.CreateAsync(Input(strangersQuiz, topic), CoTeacher, false)).Error);
    }

    [Fact]
    public async Task Create_UsesTheCourseOwnersScales_NotTheCoTeachers()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var quiz = await AddQuizAsync();
        var ownersScale = new GradeScale { Name = "Строга", OwnerId = Owner, Three = 40, Four = 60, Five = 75, Six = 90 };
        var coTeachersScale = new GradeScale { Name = "Моя", OwnerId = CoTeacher, Three = 40, Four = 60, Five = 75, Six = 90 };
        _context.GradeScales.AddRange(ownersScale, coTeachersScale);
        await _context.SaveChangesAsync();

        Assert.Equal(ServiceError.Invalid, (await _exams.CreateAsync(Input(quiz, topic, scaleId: coTeachersScale.Id), CoTeacher, false)).Error);
        Assert.True((await _exams.CreateAsync(Input(quiz, topic, scaleId: ownersScale.Id), CoTeacher, false)).Succeeded);
    }

    [Fact]
    public async Task AssignableQuizzes_ForACourse_AreTheTeachersCatalogQuizzesAndTheCoursesOwn()
    {
        var course = AddCourse();
        var other = AddCourse();
        var mine = await AddQuizAsync();
        var courses = await AddQuizAsync(owner: Owner, courseId: course.Id);
        await AddQuizAsync(courseId: other.Id);
        await AddQuizAsync(owner: Stranger);

        var quizzes = await _exams.GetAssignableQuizzesAsync(CoTeacher, course.Id);

        Assert.Equal(new[] { mine.Id, courses.Id }.Order(), quizzes.Select(q => q.Id).Order());
    }

    // ---------- Management ----------

    [Fact]
    public async Task TheCoursesTeachers_AndTheAdministrator_ManageTheExam_OtherTeachersDoNot()
    {
        var (_, _, exam) = await ArrangeAsync();

        Assert.True((await _exams.GetResultsAsync(exam.Id, Owner, false, 1)).Succeeded);
        Assert.True((await _exams.GetResultsAsync(exam.Id, CoTeacher, false, 1)).Succeeded);
        Assert.True((await _exams.GetResultsAsync(exam.Id, "admin", true, 1)).Succeeded);
        Assert.Equal(ServiceError.Forbidden, (await _exams.GetResultsAsync(exam.Id, Stranger, false, 1)).Error);
        Assert.Equal(ServiceError.Forbidden, (await _exams.SetOpenAsync(exam.Id, false, Student, false)).Error);
        Assert.True((await _exams.SetResultsReleasedAsync(exam.Id, true, Owner, false)).Succeeded);
    }

    [Fact]
    public async Task TheExamsPanel_ListsTheCourseExam_ForTheCoursesTeachersOnly()
    {
        var (course, _, exam) = await ArrangeAsync();

        Assert.Equal(exam.Id, Assert.Single(await _exams.GetForOwnerAsync(Owner)).Exam.Id);
        Assert.Single(await _exams.GetForOwnerAsync(CoTeacher, courseId: course.Id));
        Assert.Empty(await _exams.GetForOwnerAsync(Stranger));
        Assert.Single(await _exams.GetForOwnerAsync(null));
        Assert.Equal("Информатика 8", (await _exams.GetByIdAsync(exam.Id))!.TargetName);
    }

    [Fact]
    public async Task TheCode_DoesNotOpenACourseExam()
    {
        var (_, _, exam) = await ArrangeAsync();

        Assert.Equal(ServiceError.NotFound, (await _quizzes.FindExamAsync(exam.Code)).Error);
        Assert.Equal(ServiceError.NotFound, (await _quizzes.StartExamAsync(exam.Code, "Ива Петрова", "3")).Error);
    }

    // ---------- The student ----------

    [Fact]
    public async Task Entry_ForAStudent_ShowsTheExamAndThatItCanStart()
    {
        var (course, _, exam) = await ArrangeAsync();

        var entry = (await _courseExams.GetEntryAsync(exam.Id, Student)).Value!;

        Assert.Equal((exam.Id, "Цикли — проверка", course.Id, "Информатика 8", 20), (entry.ExamId, entry.Title, entry.CourseId, entry.CourseTitle, entry.TimeLimitMinutes!.Value));
        Assert.True(entry.CanStart);
        Assert.Null(entry.Token);
    }

    [Fact]
    public async Task Start_UsesTheProfile_AndAgainReturnsTheSameAttempt()
    {
        var (_, _, exam) = await ArrangeAsync();

        var first = (await _courseExams.StartAsync(exam.Id, Student)).Value!;
        var again = (await _courseExams.StartAsync(exam.Id, Student)).Value!;

        Assert.Equal(first.Token, again.Token);
        var attempt = await _context.QuizAttempts.Include(a => a.Questions).SingleAsync();
        Assert.Equal((Student, "Ива Петрова", (string?)null), (attempt.UserId!, attempt.StudentName, attempt.StudentNumber));
        Assert.Equal(exam.Id, attempt.ExamAssignmentId);
        Assert.Equal(2, attempt.Questions.Count);
        Assert.Equal(first.Token, (await _courseExams.GetEntryAsync(exam.Id, Student)).Value!.Token);
    }

    [Fact]
    public async Task OnlyActiveStudents_TakeTheExam()
    {
        var (_, _, exam) = await ArrangeAsync();

        var pending = await _courseExams.StartAsync(exam.Id, Pending);
        var teacher = await _courseExams.GetEntryAsync(exam.Id, CoTeacher);

        Assert.Equal((ServiceError.Forbidden, CourseExamService.NotStudentMessage), (pending.Error, pending.Message));
        Assert.Equal((ServiceError.Forbidden, CourseExamService.ForTeachersMessage), (teacher.Error, teacher.Message));
        Assert.Equal(ServiceError.NotFound, (await _courseExams.StartAsync(exam.Id, Stranger)).Error);
        Assert.Empty(_context.QuizAttempts);
    }

    [Fact]
    public async Task AClassExam_IsNotACourseExam()
    {
        var quiz = await AddQuizAsync(owner: Owner);
        var schoolClass = (await new SchoolClassService(_context).CreateAsync("8А", Owner)).Value!;
        var exam = (await _exams.CreateAsync(new ExamAssignmentInput(quiz.Id, schoolClass.Id, null, null), Owner, false)).Value!;

        Assert.Equal(ServiceError.NotFound, (await _courseExams.GetEntryAsync(exam.Id, Student)).Error);
    }

    [Fact]
    public async Task AHiddenExam_CannotBeStarted_ButAStartedOneStillOpens()
    {
        var (_, topic, exam) = await ArrangeAsync();
        var item = await _context.CourseItems.SingleAsync(i => i.TopicId == topic.Id);
        await _courseExams.StartAsync(exam.Id, Student);
        _context.CourseMembers.Add(new CourseMember { CourseId = topic.CourseId, UserId = Stranger, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        item.IsHidden = true;
        await _context.SaveChangesAsync();

        Assert.Equal(ServiceError.NotFound, (await _courseExams.StartAsync(exam.Id, Stranger)).Error);
        Assert.True((await _courseExams.GetEntryAsync(exam.Id, Student)).Succeeded);
    }

    [Fact]
    public async Task AnExamInAHiddenTopic_CannotBeStarted()
    {
        var (_, _, exam) = await ArrangeAsync(hiddenTopic: true);

        Assert.Equal(ServiceError.NotFound, (await _courseExams.StartAsync(exam.Id, Student)).Error);
    }

    [Fact]
    public async Task AClosedExam_OrAnArchivedCourse_StartsNoNewAttempt()
    {
        var (course, _, exam) = await ArrangeAsync();
        await _exams.SetOpenAsync(exam.Id, false, Owner, false);

        Assert.Equal(ServiceError.Conflict, (await _courseExams.StartAsync(exam.Id, Student)).Error);
        Assert.False((await _courseExams.GetEntryAsync(exam.Id, Student)).Value!.CanStart);

        await _exams.SetOpenAsync(exam.Id, true, Owner, false);
        var tracked = await _context.Courses.SingleAsync(c => c.Id == course.Id);
        tracked.ArchivedOn = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        Assert.Equal(ServiceError.Conflict, (await _courseExams.StartAsync(exam.Id, Student)).Error);
    }

    [Fact]
    public async Task ASubmittedAttempt_IsGraded_AndShownToTheTeacherByName()
    {
        var (_, _, exam) = await ArrangeAsync();
        var attempt = (await _courseExams.StartAsync(exam.Id, Student)).Value!;

        await _quizzes.SubmitExamAsync(attempt.Token, SubmittedAnswer.FromChoices(new Dictionary<int, int?>()));

        var entry = (await _courseExams.GetEntryAsync(exam.Id, Student)).Value!;
        Assert.True(entry.Submitted);
        Assert.False(entry.CanStart);
        var results = (await _exams.GetResultsAsync(exam.Id, CoTeacher, false, 1)).Value!;
        Assert.Equal("Ива Петрова", Assert.Single(results.Attempts.Items).StudentName);
        Assert.Equal(ServiceError.Forbidden, (await _quizzes.GetExamResultAsync(attempt.Token)).Error);
        await _exams.SetResultsReleasedAsync(exam.Id, true, Owner, false);
        Assert.True((await _quizzes.GetExamResultAsync(attempt.Token)).Succeeded);
    }

    [Fact]
    public async Task AnotherDevice_IsNotNeeded_ForACourseExam()
    {
        var (_, _, exam) = await ArrangeAsync();
        var attempt = (await _courseExams.StartAsync(exam.Id, Student)).Value!;
        var monitor = new ExamMonitorService(_context, _quizzes);

        var result = await monitor.AllowResumeAsync(attempt.Id, CoTeacher, false);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Single((await monitor.GetMonitorAsync(exam.Id, CoTeacher, false)).Value!.Attempts);
    }

    // ---------- Courses and lessons ----------

    [Fact]
    public async Task ACourseExam_IsOfferedAndAdded_OnlyInItsOwnCourse()
    {
        var (course, topic, exam) = await ArrangeAsync();
        var other = AddCourse();
        var otherTopic = AddTopic(other);
        var courses = new CourseService(_context);
        var teacher = TestViewers.Teacher(CoTeacher);

        var offered = (await courses.GetCandidatesAsync(topic.Id, CourseItemSource.Exams, null, false, 1, teacher)).Value!;
        var offeredElsewhere = (await courses.GetCandidatesAsync(otherTopic.Id, CourseItemSource.Exams, null, false, 1, teacher)).Value!;

        Assert.Contains(offered.Items, c => c.Id == exam.Id);
        Assert.DoesNotContain(offeredElsewhere.Items, c => c.Id == exam.Id);
        Assert.Equal(ServiceError.NotFound,
            (await courses.AddItemsAsync(otherTopic.Id, new[] { new CourseTarget(CourseItemKind.Exam, exam.Id) }, teacher)).Error);
        Assert.True((await courses.GetAsync(course.Id, TestViewers.Student(Student)))!.Topics.Single().Items.Single().IsCourseExam);
    }

    [Fact]
    public async Task DeletingACourse_WithExamAttempts_IsRefused_WithoutAttempts_RemovesTheExam()
    {
        var (course, _, exam) = await ArrangeAsync();
        var courses = new CourseService(_context);
        await _courseExams.StartAsync(exam.Id, Student);

        Assert.Equal(ServiceError.Conflict, (await courses.DeleteAsync(course.Id, TestViewers.Teacher(Owner))).Error);

        _context.QuizAttempts.RemoveRange(_context.QuizAttempts);
        await _context.SaveChangesAsync();
        Assert.True((await courses.DeleteAsync(course.Id, TestViewers.Teacher(Owner))).Succeeded);
        Assert.False(await _context.ExamAssignments.AnyAsync(e => e.Id == exam.Id));
    }
}
