using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

public class CourseProgressServiceTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseProgressService _service;
    private readonly Course _course = new() { Title = "Курс", OwnerId = "owner", CreatedOn = DateTime.UtcNow, Access = CourseAccess.Public };
    private readonly CourseTopic _topic = new() { Title = "Тема", Order = 1 };
    private readonly CourseTopic _hiddenTopic = new() { Title = "Тайна тема", Order = 0, IsHidden = true };
    private int _order;

    public CourseProgressServiceTests()
    {
        _service = new CourseProgressService(_context, new CourseService(_context), new PracticeService(_context, new QuizItemService(_context)));
        _course.Topics.Add(_topic);
        _course.Topics.Add(_hiddenTopic);
        _context.Courses.Add(_course);
        foreach (var (id, role, status) in new[]
                 {
                     ("co", CourseRole.Teacher, CourseMemberStatus.Active),
                     ("a", CourseRole.Student, CourseMemberStatus.Active),
                     ("b", CourseRole.Student, CourseMemberStatus.Active),
                     ("p", CourseRole.Student, CourseMemberStatus.Pending)
                 })
        {
            _context.Users.Add(new ApplicationUser { Id = id, FirstName = id, LastName = "Т", UserName = id });
            _course.Members.Add(new CourseMember { UserId = id, Role = role, Status = status, JoinedOn = DateTime.UtcNow });
        }

        _context.SaveChanges();
    }

    private T Save<T>(T entity) where T : class
    {
        _context.Add(entity);
        _context.SaveChanges();
        return entity;
    }

    private CourseItem Place(CourseTopic? topic = null, ExamAssignment? exam = null, Assignment? assignment = null, Quiz? quiz = null, bool hidden = false) =>
        Save(new CourseItem
        {
            TopicId = (topic ?? _topic).Id, Order = ++_order, ExamAssignmentId = exam?.Id, AssignmentId = assignment?.Id, QuizId = quiz?.Id, IsHidden = hidden
        });

    private ExamAssignment Exam(string title = "Изпит", bool open = true, bool released = true) =>
        Save(new ExamAssignment
        {
            Quiz = new Quiz { Title = title, CreatedOn = DateTime.UtcNow }, CourseId = _course.Id, Code = Guid.NewGuid().ToString("N")[..6],
            IsOpen = open, ResultsReleased = released, GradingMethod = GradingMethod.TwoPlusFour, CreatedOn = DateTime.UtcNow
        });

    private QuizAttempt Attempt(ExamAssignment exam, string userId, decimal? score, int? late = null) =>
        Save(new QuizAttempt
        {
            QuizId = exam.QuizId, ExamAssignmentId = exam.Id, UserId = userId, StudentName = "x", Token = Guid.NewGuid(), LateBySeconds = late,
            StartedOn = DateTime.UtcNow, SubmittedOn = score == null ? null : DateTime.UtcNow, Score = score ?? 0, MaxScore = 10
        });

    private Assignment Homework(string title = "Домашно", double? dueInHours = null, bool open = true, bool allowLate = true) =>
        Save(new Assignment
        {
            CourseId = _course.Id, Title = title, MaxPoints = 10, HasGrade = true, GradingMethod = GradingMethod.TwoPlusFour, IsOpen = open,
            AllowLate = allowLate, DueOn = dueInHours == null ? null : DateTime.UtcNow.AddHours(dueInHours.Value), CreatedOn = DateTime.UtcNow
        });

    private void Work(Assignment assignment, string userId, SubmissionStatus status, decimal? points = null, int number = 1) =>
        Save(new AssignmentSubmission
        {
            AssignmentId = assignment.Id, UserId = userId, Number = number, Status = status, Points = points,
            SavedOn = DateTime.UtcNow, SubmittedOn = status == SubmissionStatus.Draft ? null : DateTime.UtcNow
        });

    private async Task<CourseProgress> GetAsync(string userId = "a")
    {
        var result = await _service.GetAsync(_course.Id, TestViewers.Student(userId));
        Assert.True(result.Succeeded, result.Message);
        return result.Value!;
    }

    [Fact]
    public async Task OnlyAnActiveStudentHasThePage()
    {
        Assert.True((await _service.GetAsync(_course.Id, TestViewers.Student("a"))).Succeeded);
        foreach (var viewer in new[]
                 {
                     TestViewers.Teacher("owner"), TestViewers.Teacher("co"), TestViewers.Administrator(), TestViewers.Student("p"),
                     TestViewers.Student("visitor"), ResourceViewer.Anonymous
                 })
        {
            Assert.Equal(ServiceError.Forbidden, (await _service.GetAsync(_course.Id, viewer)).Error);
        }

        _course.Access = CourseAccess.Private;
        _context.SaveChanges();
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(_course.Id, TestViewers.Student("visitor"))).Error);
    }

    [Fact]
    public async Task ShowsOnlyTheStudentsOwnWork()
    {
        var exam = Exam();
        var homework = Homework();
        Place(exam: exam);
        Place(assignment: homework);
        Attempt(exam, "b", 10);
        Work(homework, "b", SubmissionStatus.Graded, 10);
        Attempt(exam, "a", 5);

        var progress = await GetAsync();

        Assert.Equal([(GradebookState.Graded, 5m), (GradebookState.NotStarted, null)], progress.Works.Select(w => (w.Cell.State, w.Cell.Points)));
        Assert.Equal(4m, progress.Average);
        Assert.All(progress.Works, w => Assert.Null(w.Column.Average));
    }

    [Fact]
    public async Task UnreleasedResults_AreNotTold_NorSeenInTheAverage()
    {
        var hidden = Exam(released: false);
        var open = Exam();
        Place(exam: hidden);
        Place(exam: open);
        Attempt(hidden, "a", 1, late: 60);
        Attempt(open, "a", 10);

        var progress = await GetAsync();

        var work = progress.Works[0];
        Assert.Equal(new GradebookCell(GradebookState.Waiting, work.Cell.WorkId), work.Cell);
        Assert.True(work.AwaitsRelease && work.IsHandedIn && !work.CanDo);
        Assert.False(progress.Works[1].AwaitsRelease);
        Assert.Equal(6m, progress.Average);
    }

    [Fact]
    public async Task HiddenContentIsNotNamed_UnlessTheStudentHandedInWork()
    {
        var hidden = Homework("Скрито");
        var inHiddenTopic = Exam("В скрита тема");
        Exam("Извън темите");
        var done = Homework("Скрито с решение");
        var draft = Homework("Скрито с чернова");
        var both = Homework("В две теми");
        Place(assignment: hidden, hidden: true);
        Place(_hiddenTopic, exam: inHiddenTopic);
        Place(_hiddenTopic, assignment: done);
        Place(assignment: draft, hidden: true);
        Work(done, "a", SubmissionStatus.Graded, 5);
        Work(draft, "a", SubmissionStatus.Draft);
        Place(_hiddenTopic, assignment: both);
        Place(assignment: both);

        var works = (await GetAsync()).Works;

        Assert.Equal(["Скрито с решение", "В две теми"], works.Select(w => w.Column.Title));
        Assert.Equal([null, "Тема"], works.Select(w => w.Column.TopicTitle));
        Assert.Null(works[0].ItemId);
        Assert.NotNull(works[1].ItemId);
    }

    [Fact]
    public async Task WhatIsShownLater_IsNotNamed_UnlessTheStudentHasWorkInIt()
    {
        var later = Homework("По-късно");
        var laterExam = Exam("Изпит по-късно");
        var done = Homework("Предадено");
        var started = Exam("Започнат");
        foreach (var item in new[] { Place(assignment: later), Place(exam: laterExam), Place(assignment: done), Place(exam: started) })
        {
            item.VisibleFrom = DateTime.UtcNow.AddDays(1);
        }

        _context.SaveChanges();
        Work(done, "a", SubmissionStatus.Submitted);
        Attempt(started, "a", null);

        Assert.Equal(["Предадено", "Започнат"], (await GetAsync()).Works.Select(w => w.Column.Title));
        Assert.Empty((await GetAsync("b")).Works);
    }

    [Fact]
    public async Task ToDo_IsWhatCanStillBeHandedIn_TheNearestDeadlineFirst()
    {
        var noDeadline = Homework("Без срок");
        var late = Homework("Закъсняло", -1);
        var soon = Homework("Скоро", 2);
        var returned = Homework("Върнато", -2, allowLate: false);
        var past = Homework("Минало", -1, allowLate: false);
        var closed = Homework("Затворено", 2, open: false);
        var waiting = Homework("Предадено", 2);
        var graded = Homework("Оценено", 2);
        foreach (var homework in new[] { noDeadline, late, soon, returned, past, closed, waiting, graded })
        {
            Place(assignment: homework);
        }

        Work(returned, "a", SubmissionStatus.Returned);
        Work(waiting, "a", SubmissionStatus.Submitted);
        Work(graded, "a", SubmissionStatus.Graded, 1);
        Work(soon, "a", SubmissionStatus.Draft);

        var progress = await GetAsync();

        Assert.Equal(["Върнато", "Закъсняло", "Скоро", "Без срок"], progress.ToDo.Select(w => w.Column.Title));
        Assert.Equal(["Скоро"], progress.Works.Where(w => w.HasDraft).Select(w => w.Column.Title));

        _course.ArchivedOn = DateTime.UtcNow;
        _context.SaveChanges();
        Assert.Empty((await GetAsync()).ToDo);
    }

    [Fact]
    public async Task ToDo_HasOpenExams_AndAnUnfinishedOneEvenWhenClosed()
    {
        var open = Exam("Отворен");
        var started = Exam("Започнат", open: false);
        var missed = Exam("Пропуснат", open: false);
        var notHeld = Exam("Предстоящ", open: false);
        foreach (var exam in new[] { open, started, missed, notHeld })
        {
            Place(exam: exam);
        }

        Attempt(started, "a", null);
        Attempt(missed, "b", 5);

        var progress = await GetAsync();

        Assert.Equal(["Отворен", "Започнат"], progress.ToDo.Select(w => w.Column.Title));
        Assert.Equal([GradebookState.NotStarted, GradebookState.InProgress, GradebookState.Missing, GradebookState.NotStarted],
            progress.Works.Select(w => w.Cell.State));
    }

    [Fact]
    public async Task Practices_AreTheVisibleOnes_EachOnce()
    {
        Quiz Practice(string title, bool published = true) =>
            Save(new Quiz { Title = title, Mode = QuizMode.Practice, IsPublished = published, CreatedOn = DateTime.UtcNow, OwnerId = "owner" });
        var solved = Practice("Решено");
        var fresh = Practice("Ново");
        var hidden = Practice("Скрито");
        Place(quiz: solved);
        Place(quiz: fresh);
        Place(quiz: hidden, hidden: true);
        Place(quiz: Practice("Свалено", published: false));
        Place(Save(new CourseTopic { CourseId = _course.Id, Title = "Преговор", Order = 2 }), quiz: solved);
        foreach (var (user, score) in new[] { ("a", 7m), ("b", 9m) })
        {
            Save(new PracticeSession
            {
                QuizId = solved.Id, UserId = user, StartedOn = DateTime.UtcNow, SubmittedOn = DateTime.UtcNow, Score = score, MaxScore = 10
            });
        }

        var practices = (await GetAsync()).Practices;

        Assert.Equal([("Решено", "Тема", 70), ("Ново", "Тема", null)],
            practices.Select(p => (p.Title, p.TopicTitle, p.Progress?.LastPercent)));
        Assert.Equal([true, false], practices.Select(p => p.IsSolved));
    }
}
