using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

public class CourseGradebookServiceTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseGradebookService _service;
    private readonly Course _course = new() { Title = "Курс", OwnerId = "owner", CreatedOn = DateTime.UtcNow, Access = CourseAccess.Public };
    private readonly CourseTopic _topic;

    public CourseGradebookServiceTests()
    {
        _service = new CourseGradebookService(_context);
        _topic = new CourseTopic { Title = "Тема", Order = 1 };
        _course.Topics.Add(_topic);
        _context.Courses.Add(_course);
        AddUser("left", "Аня");
        foreach (var (id, first, role, status) in new[]
                 {
                     ("co", "Учител", CourseRole.Teacher, CourseMemberStatus.Active),
                     ("v", "Вяра", CourseRole.Student, CourseMemberStatus.Active),
                     ("a", "Ана", CourseRole.Student, CourseMemberStatus.Active),
                     ("p", "Чакащ", CourseRole.Student, CourseMemberStatus.Pending)
                 })
        {
            AddUser(id, first);
            _course.Members.Add(new CourseMember { UserId = id, Role = role, Status = status, JoinedOn = DateTime.UtcNow });
        }

        _context.SaveChanges();
    }

    private static ResourceViewer Owner => TestViewers.Teacher("owner");

    private void AddUser(string id, string first) =>
        _context.Users.Add(new ApplicationUser { Id = id, FirstName = first, LastName = "Т", UserName = id });

    private T Save<T>(T entity) where T : class
    {
        _context.Add(entity);
        _context.SaveChanges();
        return entity;
    }

    private void Place(CourseTopic topic, int order, ExamAssignment? exam = null, Assignment? assignment = null, bool hidden = false) =>
        Save(new CourseItem { TopicId = topic.Id, Order = order, ExamAssignmentId = exam?.Id, AssignmentId = assignment?.Id, IsHidden = hidden });

    private ExamAssignment Exam(string title = "Изпит", bool open = true, GradingMethod method = GradingMethod.Thresholds) =>
        Save(new ExamAssignment
        {
            Quiz = new Quiz { Title = title, CreatedOn = DateTime.UtcNow }, CourseId = _course.Id, Code = Guid.NewGuid().ToString("N")[..6],
            IsOpen = open, GradingMethod = method, CreatedOn = DateTime.UtcNow
        });

    private QuizAttempt Attempt(ExamAssignment exam, string userId, decimal? score, decimal max = 10) =>
        Save(new QuizAttempt
        {
            QuizId = exam.QuizId, ExamAssignmentId = exam.Id, UserId = userId, StudentName = "Старо име", Token = Guid.NewGuid(),
            StartedOn = DateTime.UtcNow, SubmittedOn = score == null ? null : DateTime.UtcNow, Score = score ?? 0, MaxScore = max
        });

    private Assignment Homework(string title = "Домашно", bool graded = true, DateTime? due = null) =>
        Save(new Assignment
        {
            CourseId = _course.Id, Title = title, MaxPoints = 10, HasGrade = graded, GradingMethod = GradingMethod.TwoPlusFour,
            DueOn = due, CreatedOn = DateTime.UtcNow
        });

    private AssignmentSubmission Work(Assignment assignment, string userId, SubmissionStatus status, decimal? points = null,
        int number = 1, int? late = null) =>
        Save(new AssignmentSubmission
        {
            AssignmentId = assignment.Id, UserId = userId, Number = number, Status = status, Points = points, LateBySeconds = late,
            SavedOn = DateTime.UtcNow, SubmittedOn = status == SubmissionStatus.Draft ? null : DateTime.UtcNow
        });

    private async Task<CourseGradebook> GetAsync()
    {
        var result = await _service.GetAsync(_course.Id, Owner);
        Assert.True(result.Succeeded, result.Message);
        return result.Value!;
    }

    private static GradebookRow RowOf(CourseGradebook book, string userId) => book.Rows.Single(r => r.UserId == userId);

    [Fact]
    public async Task OnlyTheTeachersAndAdministratorsReadIt()
    {
        foreach (var viewer in new[] { Owner, TestViewers.Teacher("co"), TestViewers.Administrator() })
        {
            Assert.True((await _service.GetAsync(_course.Id, viewer)).Succeeded);
        }

        foreach (var viewer in new[]
                 {
                     TestViewers.Student("a"), TestViewers.Student("p"), TestViewers.Teacher("other"), TestViewers.Parent("x"), ResourceViewer.Anonymous
                 })
        {
            Assert.Equal(ServiceError.Forbidden, (await _service.GetAsync(_course.Id, viewer)).Error);
        }

        _course.Access = CourseAccess.Private;
        _context.SaveChanges();
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(_course.Id, TestViewers.Teacher("other"))).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(999, Owner)).Error);
    }

    [Fact]
    public async Task AnArchivedCourseIsStillRead_AndAnEmptyOneHasNoColumns()
    {
        _course.ArchivedOn = DateTime.UtcNow;
        _context.SaveChanges();

        var book = await GetAsync();

        Assert.Empty(book.Columns);
        Assert.Equal(["Ана Т", "Вяра Т"], book.Rows.Select(r => r.StudentName));
        Assert.All(book.Rows, r => Assert.Null(r.Average));
    }

    [Fact]
    public async Task WorkForAGroup_IsMissingOnlyForItsStudents_AndHandedInWorkStays()
    {
        var (first, second) = (new CourseGroup { CourseId = _course.Id, Name = "А" }, new CourseGroup { CourseId = _course.Id, Name = "Б" });
        _context.AddRange(first, second);
        _course.Members.Single(m => m.UserId == "a").Group = first;
        var past = DateTime.UtcNow.AddDays(-1);
        var (forA, forB, all) = (Homework("За А", due: past), Homework("За Б", due: past), Homework("За всички", due: past));
        Place(_topic, 1, assignment: forA);
        Place(_topic, 2, assignment: forB);
        Place(_topic, 3, assignment: all);
        _topic.Items.Single(i => i.AssignmentId == forA.Id).Groups.Add(first);
        _topic.Items.Single(i => i.AssignmentId == forB.Id).Groups.Add(second);
        _context.SaveChanges();
        Work(forB, "a", SubmissionStatus.Graded, 10);

        var book = await GetAsync();

        Assert.Equal([GradebookState.Missing, GradebookState.Graded, GradebookState.Missing], RowOf(book, "a").Cells.Select(c => c.State));
        Assert.Equal([GradebookState.NotForStudent, GradebookState.NotForStudent, GradebookState.Missing], RowOf(book, "v").Cells.Select(c => c.State));
        Assert.Equal(["А", "Б", null], book.Columns.Select(c => c.Groups?.Single()));
        Assert.Equal(("А", null), (RowOf(book, "a").Group?.Name, RowOf(book, "v").Group?.Name));
        Assert.Equal([("А", 1), ("Б", 0)], book.Groups.Select(g => (g.Name, g.Students)));
    }

    [Fact]
    public async Task ColumnsAreInTheOrderOfTheCourse_WithTheUnplacedLast()
    {
        var unplaced = Exam("Извън темите");
        var second = Exam("Втори");
        var first = Homework("Първо");
        var hidden = Homework("Скрито");
        var last = Save(new CourseTopic { CourseId = _course.Id, Title = "Последна", Order = 2 });
        Place(last, 1, exam: second);
        Place(_topic, 2, assignment: hidden, hidden: true);
        Place(_topic, 1, assignment: first);

        var columns = (await GetAsync()).Columns;

        Assert.Equal(["Първо", "Скрито", "Втори", "Извън темите"], columns.Select(c => c.Title));
        Assert.Equal(["Тема", "Тема", "Последна", null], columns.Select(c => c.TopicTitle));
        Assert.Equal([false, true, false, true], columns.Select(c => c.IsHidden));
        Assert.Equal(unplaced.Id, columns[3].Id);
    }

    [Fact]
    public async Task AnExamInTwoTopicsIsOneColumn_AndVisibleWhenOneOfThemIs()
    {
        var exam = Exam();
        var second = Save(new CourseTopic { CourseId = _course.Id, Title = "Преговор", Order = 2 });
        Place(_topic, 1, exam: exam, hidden: true);
        Place(second, 1, exam: exam);

        var column = Assert.Single((await GetAsync()).Columns);

        Assert.Equal(("Тема", false), (column.TopicTitle, column.IsHidden));
    }

    [Fact]
    public async Task AColumnThatWaitsForItsTime_SaysFromWhen()
    {
        var (sooner, later) = (DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(5));
        var topic = Save(new CourseTopic { CourseId = _course.Id, Title = "После", Order = 2, VisibleFrom = later });
        var waits = Homework("Чака");
        var twice = Homework("На две места");
        var hidden = Homework("Скрито");
        var shown = Homework("Показано на едно място");
        void Put(CourseTopic at, int order, Assignment what, DateTime? from = null, bool isHidden = false) => Save(new CourseItem
        {
            TopicId = at.Id, Order = order, AssignmentId = what.Id, VisibleFrom = from, IsHidden = isHidden
        });
        Put(topic, 1, waits, sooner);
        Put(_topic, 1, twice, sooner);
        Put(topic, 2, twice);
        Put(topic, 3, hidden, isHidden: true);
        Put(_topic, 2, shown);
        Put(topic, 4, shown);

        var columns = (await GetAsync()).Columns.ToDictionary(c => c.Title, c => (c.IsHidden, c.ShownFrom));

        Assert.Equal((true, later), columns["Чака"]);
        Assert.Equal((true, sooner), columns["На две места"]);
        Assert.Equal((true, null), columns["Скрито"]);
        Assert.Equal((false, null), columns["Показано на едно място"]);
    }

    [Fact]
    public async Task MarksFollowTheGradingOfEachColumn_AndAreAveraged()
    {
        var exam = Exam();
        var formula = Exam(method: GradingMethod.TimesSix);
        var homework = Homework();
        Attempt(exam, "a", 7, 10);
        Attempt(formula, "a", 14.5m, 20);
        Work(homework, "a", SubmissionStatus.Graded, 10);
        Attempt(exam, "v", 2, 10);

        var book = await GetAsync();

        var ana = RowOf(book, "a");
        Assert.Equal([5m, 4.35m, 6m], ana.Cells.Select(c => c.Mark));
        Assert.Equal((14.5m, 20m), (ana.Cells[1].Points, ana.Cells[1].MaxPoints));
        Assert.Equal(10m, ana.Cells[2].MaxPoints);
        Assert.Equal(5.12m, ana.Average);
        Assert.Equal(2m, RowOf(book, "v").Average);
        Assert.Equal([3.5m, 4.35m, 6m], book.Columns.Select(c => c.Average));
    }

    [Fact]
    public async Task PointsWithoutAGradeAreShown_ButNotAveraged()
    {
        Work(Homework(graded: false), "a", SubmissionStatus.Graded, 3);
        Attempt(Exam(), "a", 0, 0);

        var row = RowOf(await GetAsync(), "a");

        Assert.All(row.Cells, c => Assert.Equal((GradebookState.Graded, null), (c.State, c.Mark)));
        Assert.Contains(row.Cells, c => c.Points == 3);
        Assert.Null(row.Average);
    }

    [Fact]
    public async Task AnExamInProgressOrStillBeingChecked_HasNoPoints()
    {
        var exam = Exam();
        Attempt(exam, "a", null);
        var question = Save(new Question { Quiz = exam.Quiz, Text = "Код", Type = QuestionType.Code, Order = 1 });
        var pending = Attempt(exam, "v", 5);
        Save(new AttemptAnswer { AttemptId = pending.Id, QuestionId = question.Id, CodeCheckPending = true });

        var book = await GetAsync();

        Assert.Equal(GradebookState.InProgress, RowOf(book, "a").Cells[0].State);
        var cell = RowOf(book, "v").Cells[0];
        Assert.Equal((GradebookState.Checking, pending.Id), (cell.State, cell.WorkId));
        Assert.Null(cell.Points);
        Assert.Null(book.Columns[0].Average);
    }

    [Fact]
    public async Task AMissedExam_IsMissingOnlyAfterItWasHeldAndClosed()
    {
        var notHeld = Exam(open: false);
        var open = Exam();
        var held = Exam(open: false);
        Attempt(open, "a", 5);
        Attempt(held, "a", 5);

        var row = RowOf(await GetAsync(), "v");

        Assert.Equal([GradebookState.NotStarted, GradebookState.NotStarted, GradebookState.Missing], row.Cells.Select(c => c.State));
        Assert.Null(row.Average);
        Assert.NotEqual(held.Id, notHeld.Id);
    }

    [Fact]
    public async Task AnAssignmentIsMissingAfterTheDeadline_AndADraftIsNotTold()
    {
        var past = Homework(due: DateTime.UtcNow.AddMinutes(-1));
        var future = Homework(due: DateTime.UtcNow.AddDays(1));
        Homework();
        Work(past, "a", SubmissionStatus.Draft);
        Work(future, "a", SubmissionStatus.Draft);

        var row = RowOf(await GetAsync(), "a");

        Assert.Equal([GradebookState.Missing, GradebookState.NotStarted, GradebookState.NotStarted], row.Cells.Select(c => c.State));
        Assert.All(row.Cells, c => Assert.Null(c.WorkId));
        Assert.Null(row.Average);
    }

    [Fact]
    public async Task TheLastWorkHandedInCounts_AndLatenessStays()
    {
        var homework = Homework();
        Work(homework, "a", SubmissionStatus.Returned, late: 60);
        var second = Work(homework, "a", SubmissionStatus.Submitted, number: 2);
        Work(homework, "v", SubmissionStatus.Returned);
        Work(homework, "v", SubmissionStatus.Draft, number: 2);

        var book = await GetAsync();

        Assert.Equal(new GradebookCell(GradebookState.Waiting, second.Id, IsLate: true), RowOf(book, "a").Cells[0]);
        Assert.Equal(GradebookState.Returned, RowOf(book, "v").Cells[0].State);
        Assert.Equal(1, book.Columns[0].Waiting);
    }

    [Fact]
    public async Task StudentsWhoLeftAreLast_AndDoNotChangeTheColumnAverage()
    {
        var exam = Exam();
        Attempt(exam, "left", 10);
        Attempt(exam, "v", 2);
        AddUser("unfinished", "Иво");
        Attempt(exam, "unfinished", null);

        var book = await GetAsync();

        Assert.Equal(["Ана Т", "Вяра Т", "Аня Т"], book.Rows.Select(r => r.StudentName));
        Assert.Equal([true, true, false], book.Rows.Select(r => r.IsMember));
        Assert.Equal(6m, book.Rows[2].Average);
        Assert.Equal(2m, book.Columns[0].Average);
    }

    [Fact]
    public async Task ClassExamsAndOtherCoursesStayOut()
    {
        var other = Save(new Course { Title = "Друг", OwnerId = "owner", CreatedOn = DateTime.UtcNow });
        Save(new Assignment { CourseId = other.Id, Title = "Чуждо", CreatedOn = DateTime.UtcNow });
        var classExam = Save(new ExamAssignment
        {
            Quiz = new Quiz { Title = "За клас", CreatedOn = DateTime.UtcNow }, Code = "CLASS1", CreatedOn = DateTime.UtcNow,
            SchoolClass = new SchoolClass { Name = "8а", OwnerId = "owner", CreatedOn = DateTime.UtcNow }
        });
        Place(_topic, 1, exam: classExam);

        Assert.Empty((await GetAsync()).Columns);
    }
}
