using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Lessons;

namespace SchoolLibrary.Tests.Services;

public class LessonServiceTests
{
    private const string Teacher = "teacher-1";
    private const string OtherTeacher = "teacher-2";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly LessonService _service;
    private readonly Category _math = new() { Name = "Математика" };
    private readonly Category _music = new() { Name = "Музика" };

    public LessonServiceTests()
    {
        _service = new LessonService(_context);
        _context.Categories.AddRange(_math, _music);
        _context.SaveChanges();
    }

    private Resource AddResource(string title, ResourceKind kind, string? owner = Teacher,
        ResourceAudience audience = ResourceAudience.Everyone, Category? subject = null, DateTime? createdOn = null)
    {
        var resource = new Resource
        {
            Title = title,
            Author = "Автор " + title,
            Url = kind == ResourceKind.Upload ? string.Empty : "https://example.com/" + Guid.NewGuid(),
            Kind = kind,
            OwnerId = owner,
            Audience = audience,
            CreatedOn = createdOn ?? DateTime.UtcNow
        };
        if (subject != null)
        {
            resource.Categories.Add(subject);
        }

        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    private Resource AddLesson(string owner = Teacher, Category? subject = null) =>
        AddResource("Дроби", ResourceKind.Lesson, owner, subject: subject);

    private Quiz AddQuiz(string title, string? owner = Teacher, bool published = true, QuizMode mode = QuizMode.Practice)
    {
        var quiz = new Quiz { Title = title, OwnerId = owner, IsPublished = published, Mode = mode, CreatedOn = DateTime.UtcNow };
        _context.Quizzes.Add(quiz);
        _context.SaveChanges();
        return quiz;
    }

    private ExamAssignment AddExam(string title, string owner = Teacher, bool open = true)
    {
        var quiz = AddQuiz(title, owner);
        var schoolClass = new SchoolClass { Name = "5А " + Guid.NewGuid().ToString("N")[..4], OwnerId = owner, CreatedOn = DateTime.UtcNow };
        var exam = new ExamAssignment
        {
            Quiz = quiz,
            SchoolClass = schoolClass,
            Code = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
            IsOpen = open,
            CreatedOn = DateTime.UtcNow
        };
        _context.ExamAssignments.Add(exam);
        _context.SaveChanges();
        return exam;
    }

    private static LessonTarget R(Resource r) => new(LessonStepKind.Resource, r.Id);
    private static LessonTarget Q(Quiz q) => new(LessonStepKind.Quiz, q.Id);
    private static LessonTarget E(ExamAssignment e) => new(LessonStepKind.Exam, e.Id);

    // ---------- AddAsync ----------

    [Fact]
    public async Task AddAsync_AppendsAllKindsInOrder()
    {
        var lesson = AddLesson();
        var video = AddResource("Видео", ResourceKind.External);
        var pdf = AddResource("Работен лист", ResourceKind.Upload);
        var quiz = AddQuiz("Упражнение");
        var exam = AddExam("Изпит");

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(video), R(pdf), Q(quiz), E(exam) });

        Assert.True(result.Succeeded);
        Assert.Equal(4, result.Value);
        var items = _context.LessonItems.OrderBy(i => i.Order).ToList();
        Assert.Equal(new[] { 1, 2, 3, 4 }, items.Select(i => i.Order));
        Assert.Equal(video.Id, items[0].ResourceId);
        Assert.Equal(quiz.Id, items[2].QuizId);
        Assert.Equal(exam.Id, items[3].ExamAssignmentId);
    }

    [Fact]
    public async Task AddAsync_SkipsItemsAlreadyInTheLesson()
    {
        var lesson = AddLesson();
        var video = AddResource("Видео", ResourceKind.External);
        var quiz = AddQuiz("Упражнение");
        await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(video) });

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(video), Q(quiz), Q(quiz) });

        Assert.Equal(1, result.Value);
        Assert.Equal(2, _context.LessonItems.Count());
        Assert.Equal(2, _context.LessonItems.Single(i => i.QuizId == quiz.Id).Order);
    }

    [Fact]
    public async Task AddAsync_OtherTeacher_IsForbidden()
    {
        var lesson = AddLesson();
        var video = AddResource("Видео", ResourceKind.External);

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(OtherTeacher), new[] { R(video) });

        Assert.Equal(ServiceError.Forbidden, result.Error);
        Assert.Empty(_context.LessonItems);
    }

    [Fact]
    public async Task AddAsync_AdministratorOnSomeoneElsesLesson_IsForbidden()
    {
        var lesson = AddLesson();
        var video = AddResource("Видео", ResourceKind.External);

        var result = await _service.AddAsync(lesson.Id, TestViewers.Administrator(), new[] { R(video) });

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task AddAsync_ResourceThatIsNotALesson_IsNotFound()
    {
        var notLesson = AddResource("Видео", ResourceKind.External);
        var other = AddResource("Друго", ResourceKind.External);

        var result = await _service.AddAsync(notLesson.Id, TestViewers.Teacher(Teacher), new[] { R(other) });

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task AddAsync_Nothing_IsInvalid()
    {
        var lesson = AddLesson();

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), Array.Empty<LessonTarget>());

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task AddAsync_AnotherLessonOrItself_IsRefused()
    {
        var lesson = AddLesson();
        var otherLesson = AddLesson();

        var other = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(otherLesson) });
        var self = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(lesson) });

        Assert.Equal(ServiceError.NotFound, other.Error);
        Assert.Equal(ServiceError.NotFound, self.Error);
        Assert.Empty(_context.LessonItems);
    }

    [Fact]
    public async Task AddAsync_ResourceHiddenFromTheTeacher_IsRefused()
    {
        var lesson = AddLesson();
        var hidden = AddResource("Лично", ResourceKind.Upload, owner: OtherTeacher, audience: ResourceAudience.None);

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(hidden) });

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task AddAsync_OtherTeachersResource_IsAllowed()
    {
        var lesson = AddLesson();
        var shared = AddResource("Чужд материал", ResourceKind.Upload, owner: OtherTeacher);

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(shared) });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task AddAsync_OtherTeachersQuizOrExam_IsRefused()
    {
        var lesson = AddLesson();
        var quiz = AddQuiz("Чуждо", OtherTeacher);
        var exam = AddExam("Чужд изпит", OtherTeacher);

        var byQuiz = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { Q(quiz) });
        var byExam = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { E(exam) });

        Assert.Equal(ServiceError.NotFound, byQuiz.Error);
        Assert.Equal(ServiceError.NotFound, byExam.Error);
    }

    [Fact]
    public async Task AddAsync_OldExamModeQuiz_IsRefused()
    {
        var lesson = AddLesson();
        var quiz = AddQuiz("Стар изпит", mode: QuizMode.Exam);

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { Q(quiz) });

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task AddAsync_OneBadItem_AddsNothing()
    {
        var lesson = AddLesson();
        var video = AddResource("Видео", ResourceKind.External);

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher),
            new[] { R(video), new LessonTarget(LessonStepKind.Quiz, 9999) });

        Assert.False(result.Succeeded);
        Assert.Empty(_context.LessonItems);
    }

    [Fact]
    public async Task AddAsync_OverTheLimit_IsInvalid()
    {
        var lesson = AddLesson();
        var targets = Enumerable.Range(0, LessonItem.MaxPerLesson + 1)
            .Select(i => R(AddResource("Р" + i, ResourceKind.External)))
            .ToList();

        var result = await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), targets);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Empty(_context.LessonItems);
    }

    // ---------- GetPathAsync ----------

    [Fact]
    public async Task GetPathAsync_NotALesson_IsNull()
    {
        var video = AddResource("Видео", ResourceKind.External);

        Assert.Null(await _service.GetPathAsync(video.Id, TestViewers.Student("s")));
        Assert.Null(await _service.GetPathAsync(9999, TestViewers.Student("s")));
    }

    [Fact]
    public async Task GetPathAsync_LessonHiddenFromViewer_IsNull()
    {
        var lesson = AddResource("Само за учители", ResourceKind.Lesson, audience: ResourceAudience.Teachers);

        Assert.Null(await _service.GetPathAsync(lesson.Id, TestViewers.Student("s")));
        Assert.NotNull(await _service.GetPathAsync(lesson.Id, TestViewers.Teacher(Teacher)));
    }

    [Fact]
    public async Task GetPathAsync_StudentSeesOnlyWhatTheyMay_NumberedFromTwo()
    {
        var lesson = AddLesson();
        var video = AddResource("Видео", ResourceKind.External);
        var teachersOnly = AddResource("За учители", ResourceKind.Upload, audience: ResourceAudience.Teachers);
        var draft = AddQuiz("Чернова", published: false);
        var quiz = AddQuiz("Упражнение");
        var exam = AddExam("Изпит", open: false);
        await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(video), R(teachersOnly), Q(draft), Q(quiz), E(exam) });

        var path = await _service.GetPathAsync(lesson.Id, TestViewers.Student("s"));

        Assert.NotNull(path);
        Assert.False(path.CanEdit);
        Assert.Equal(new[] { "Видео", "Упражнение", "Изпит" }, path.Steps.Select(s => s.Title));
        Assert.Equal(new[] { 2, 3, 4 }, path.Steps.Select(s => s.Number));
        Assert.Equal(4, path.Count);
        var examStep = path.Steps[2];
        Assert.True(examStep.IsClosed);
        Assert.Equal(LessonStepLooks.ExamIcon, examStep.Icon);
        Assert.NotNull(examStep.ClassName);
    }

    [Fact]
    public async Task GetPathAsync_TeacherSeesEverythingWithMarks()
    {
        var lesson = AddLesson();
        var teachersOnly = AddResource("За учители", ResourceKind.Upload, audience: ResourceAudience.Teachers);
        var draft = AddQuiz("Чернова", published: false);
        var gone = AddResource("Чужд", ResourceKind.External, owner: OtherTeacher);
        await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(teachersOnly), Q(draft), R(gone) });
        gone.Audience = ResourceAudience.Students; // its owner hid it from teachers later
        _context.SaveChanges();

        var path = await _service.GetPathAsync(lesson.Id, TestViewers.Teacher(Teacher));

        Assert.NotNull(path);
        Assert.True(path.CanEdit);
        Assert.Equal(3, path.Steps.Count);
        Assert.True(path.Steps[0].HiddenFromStudents);
        Assert.True(path.Steps[1].HiddenFromStudents);
        Assert.False(path.Steps[2].IsAvailable);
        Assert.Equal("Недостъпен ресурс", path.Steps[2].Title);
        Assert.Null(path.Find(LessonStepKind.Resource, gone.Id));
        Assert.Equal(2, path.Find(LessonStepKind.Resource, teachersOnly.Id)!.Number);
    }

    [Fact]
    public async Task GetPathAsync_DeletedItemDisappears()
    {
        var lesson = AddLesson();
        var quiz = AddQuiz("Упражнение");
        await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { Q(quiz) });

        _context.Quizzes.Remove(quiz);
        _context.SaveChanges();

        var path = await _service.GetPathAsync(lesson.Id, TestViewers.Teacher(Teacher));
        Assert.Empty(path!.Steps);
    }

    // ---------- RemoveAsync / MoveAsync / SetNoteAsync ----------

    private async Task<(Resource Lesson, List<LessonItem> Items)> ThreeStepsAsync()
    {
        var lesson = AddLesson();
        var targets = new[] { "А", "Б", "В" }.Select(t => R(AddResource(t, ResourceKind.External))).ToList();
        await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), targets);
        return (lesson, _context.LessonItems.OrderBy(i => i.Order).ToList());
    }

    private string[] Titles(int lessonId) => _context.LessonItems
        .Where(i => i.LessonId == lessonId)
        .OrderBy(i => i.Order)
        .Select(i => i.Resource!.Title)
        .ToArray();

    [Fact]
    public async Task RemoveAsync_RenumbersTheRest()
    {
        var (lesson, items) = await ThreeStepsAsync();

        var result = await _service.RemoveAsync(items[0].Id, TestViewers.Teacher(Teacher));

        Assert.True(result.Succeeded);
        Assert.Equal(new[] { "Б", "В" }, Titles(lesson.Id));
        Assert.Equal(new[] { 1, 2 }, _context.LessonItems.OrderBy(i => i.Order).Select(i => i.Order));
    }

    [Fact]
    public async Task RemoveAsync_OtherTeacherOrMissing_Fails()
    {
        var (_, items) = await ThreeStepsAsync();

        Assert.Equal(ServiceError.Forbidden, (await _service.RemoveAsync(items[0].Id, TestViewers.Teacher(OtherTeacher))).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RemoveAsync(9999, TestViewers.Teacher(Teacher))).Error);
        Assert.Equal(3, _context.LessonItems.Count());
    }

    [Fact]
    public async Task MoveAsync_SwapsWithNeighbour_AndStopsAtTheEnds()
    {
        var (lesson, items) = await ThreeStepsAsync();

        await _service.MoveAsync(items[2].Id, TestViewers.Teacher(Teacher), -1);
        Assert.Equal(new[] { "А", "В", "Б" }, Titles(lesson.Id));

        await _service.MoveAsync(items[0].Id, TestViewers.Teacher(Teacher), -1);
        Assert.Equal(new[] { "А", "В", "Б" }, Titles(lesson.Id));

        await _service.MoveAsync(items[0].Id, TestViewers.Teacher(Teacher), 1);
        Assert.Equal(new[] { "В", "А", "Б" }, Titles(lesson.Id));
    }

    [Fact]
    public async Task MoveAsync_OtherTeacher_IsForbidden()
    {
        var (_, items) = await ThreeStepsAsync();

        var result = await _service.MoveAsync(items[1].Id, TestViewers.Teacher(OtherTeacher), -1);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task SetNoteAsync_TidiesEmptiesAndRefusesLong()
    {
        var (_, items) = await ThreeStepsAsync();
        var viewer = TestViewers.Teacher(Teacher);

        await _service.SetNoteAsync(items[0].Id, viewer, "  Гледай\r\nдо 5:30  ");
        Assert.Equal("Гледай до 5:30", _context.LessonItems.Find(items[0].Id)!.Note);

        await _service.SetNoteAsync(items[0].Id, viewer, "   ");
        Assert.Null(_context.LessonItems.Find(items[0].Id)!.Note);

        var tooLong = await _service.SetNoteAsync(items[0].Id, viewer, new string('а', LessonItem.MaxNoteLength + 1));
        Assert.Equal(ServiceError.Invalid, tooLong.Error);

        Assert.Equal(ServiceError.Forbidden, (await _service.SetNoteAsync(items[0].Id, TestViewers.Teacher(OtherTeacher), "x")).Error);
    }

    // ---------- GetCandidatesAsync ----------

    [Fact]
    public async Task GetCandidatesAsync_Free_SameSubjectSearchAndAddedMark()
    {
        var lesson = AddLesson(subject: _math);
        var mathVideo = AddResource("Дроби видео", ResourceKind.External, subject: _math, createdOn: DateTime.UtcNow.AddDays(-1));
        AddResource("Песен", ResourceKind.External, subject: _music);
        AddResource("Качен по математика", ResourceKind.Upload, subject: _math);
        var mathGame = AddResource("Игра с дроби", ResourceKind.External, subject: _math);
        await _service.AddAsync(lesson.Id, TestViewers.Teacher(Teacher), new[] { R(mathVideo) });

        var same = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(Teacher), LessonCandidateSource.Free, null, true, 1);
        var all = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(Teacher), LessonCandidateSource.Free, null, false, 1);
        var search = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(Teacher), LessonCandidateSource.Free, "  ВИДЕО ", false, 1);

        Assert.Equal(new[] { mathGame.Id, mathVideo.Id }, same.Value!.Items.Select(c => c.Id));
        Assert.True(same.Value.Items[1].AlreadyAdded);
        Assert.False(same.Value.Items[0].AlreadyAdded);
        Assert.Equal(3, all.Value!.TotalCount);
        Assert.Equal(mathVideo.Id, Assert.Single(search.Value!.Items).Id);
    }

    [Fact]
    public async Task GetCandidatesAsync_Uploads_OnlyUploadsVisibleToTheTeacher()
    {
        var lesson = AddLesson();
        var mine = AddResource("Мой PDF", ResourceKind.Upload);
        AddResource("Скрит", ResourceKind.Upload, owner: OtherTeacher, audience: ResourceAudience.None);
        AddResource("Връзка", ResourceKind.External);

        var result = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(Teacher), LessonCandidateSource.Uploads, null, false, 1);

        Assert.Equal(mine.Id, Assert.Single(result.Value!.Items).Id);
    }

    [Fact]
    public async Task GetCandidatesAsync_QuizzesAndExams_OnlyTheTeachersOwn()
    {
        var lesson = AddLesson();
        var mine = AddQuiz("Мое упражнение", published: false);
        AddQuiz("Чуждо", OtherTeacher);
        AddQuiz("Стар изпит", mode: QuizMode.Exam);
        var exam = AddExam("Мой изпит");
        AddExam("Чужд изпит", OtherTeacher);

        var quizzes = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(Teacher), LessonCandidateSource.Quizzes, null, false, 1);
        var exams = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(Teacher), LessonCandidateSource.Exams, "мой", false, 1);

        // The exam's own quiz is also the teacher's practice quiz
        Assert.Contains(quizzes.Value!.Items, c => c.Id == mine.Id && c.Detail.StartsWith("Непубликувано"));
        Assert.DoesNotContain(quizzes.Value.Items, c => c.Title is "Чуждо" or "Стар изпит");
        var only = Assert.Single(exams.Value!.Items);
        Assert.Equal(exam.Id, only.Id);
        Assert.Equal(LessonStepKind.Exam, only.Kind);
    }

    [Fact]
    public async Task GetCandidatesAsync_Paging()
    {
        var lesson = AddLesson();
        for (var i = 0; i < 12; i++)
        {
            AddResource("Р" + i, ResourceKind.External, createdOn: DateTime.UtcNow.AddMinutes(i));
        }

        var second = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(Teacher), LessonCandidateSource.Free, null, false, 2, 5);

        Assert.Equal(12, second.Value!.TotalCount);
        Assert.Equal(new[] { "Р6", "Р5", "Р4", "Р3", "Р2" }, second.Value.Items.Select(c => c.Title));
    }

    [Fact]
    public async Task GetCandidatesAsync_NotTheTeachersLesson_IsForbidden()
    {
        var lesson = AddLesson();

        var result = await _service.GetCandidatesAsync(lesson.Id, TestViewers.Teacher(OtherTeacher), LessonCandidateSource.Free, null, false, 1);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }
}
