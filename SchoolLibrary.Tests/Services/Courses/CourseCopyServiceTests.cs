using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>A course copied by its teachers: the content goes along, nothing about the students does.</summary>
public class CourseCopyServiceTests
{
    private const string Owner = "owner";
    private const string CoTeacher = "co-teacher";
    private const string Student = "student";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly License _license = new() { Name = "CC BY 4.0" };
    private readonly Category _math = new() { Name = "Математика" };
    private readonly GradeLevel _fifth = new() { Number = 5 };
    private readonly Course _course;
    private readonly CourseTopic _topic;

    public CourseCopyServiceTests()
    {
        _course = new Course
        {
            Title = "Дроби", Description = "**Описание**", Access = CourseAccess.Public, License = _license, OwnerId = Owner,
            EnrollCode = "ABCDEFGH", RequireApproval = true, CreatedOn = DateTime.UtcNow.AddYears(-1)
        };
        _course.Categories.Add(_math);
        _course.GradeLevels.Add(_fifth);
        _course.Members.Add(new CourseMember { UserId = CoTeacher, Role = CourseRole.Teacher, JoinedOn = DateTime.UtcNow });
        _course.Members.Add(new CourseMember { UserId = Student, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        _course.Topics.Add(new CourseTopic { Order = 1, Title = "Новини", IsAnnouncements = true });
        _course.Announcements.Add(new CourseAnnouncement { Text = "Утре е контролното", CreatedOn = DateTime.UtcNow });
        _topic = new CourseTopic { Order = 2, Title = "Събиране", Summary = "Накратко" };
        _course.Topics.Add(_topic);
        _context.Courses.Add(_course);
        _context.SaveChanges();
    }

    private CourseCopyService Service(IFileStorage? storage = null) => new(_context, storage ?? _storage);

    private Resource AddResource(string title, bool own = true, ResourceKind kind = ResourceKind.External,
        string? owner = Owner, ResourceAudience audience = ResourceAudience.Everyone)
    {
        var resource = new Resource
        {
            Title = title, Author = "Автор", Source = "Източник", Description = "Описание", Kind = kind, Audience = audience,
            Url = kind == ResourceKind.Upload ? "" : "https://example.com/" + title,
            NormalizedUrl = kind == ResourceKind.Upload ? null : "example.com/" + title,
            OwnerId = owner, CourseId = own ? _course.Id : null, LicenseId = _license.Id, CreatedOn = DateTime.UtcNow.AddYears(-1)
        };
        resource.Categories.Add(_math);
        resource.GradeLevels.Add(_fifth);
        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    private Resource AddUpload(string title, bool cover = false)
    {
        var resource = AddResource(title, kind: ResourceKind.Upload);
        resource.File = new ResourceFile
        {
            StorageKey = $"resources/{title}.pdf", FileName = title + ".pdf", ContentType = "application/pdf", SizeBytes = 3,
            Sha256 = "abc", UploadedOn = DateTime.UtcNow.AddYears(-1),
            CoverKey = cover ? $"covers/{title}.jpg" : null, CoverContentType = cover ? "image/jpeg" : null
        };
        _storage.Files[$"resources/{title}.pdf"] = new byte[] { 1, 2, 3 };
        if (cover)
        {
            _storage.Files[$"covers/{title}.jpg"] = new byte[] { 9 };
        }

        _context.SaveChanges();
        return resource;
    }

    private CourseItem AddItem(Resource? resource = null, Quiz? quiz = null, bool hidden = false, DateTime? from = null, string? note = null)
    {
        var item = new CourseItem
        {
            TopicId = _topic.Id, Order = _context.CourseItems.Count() + 1, ResourceId = resource?.Id, QuizId = quiz?.Id,
            IsHidden = hidden, VisibleFrom = from, Note = note
        };
        _context.CourseItems.Add(item);
        _context.SaveChanges();
        return item;
    }

    private Quiz AddQuiz(bool own)
    {
        var quiz = new Quiz { Title = "Упражнение", OwnerId = Owner, IsPublished = true, CourseId = own ? _course.Id : null, CreatedOn = DateTime.UtcNow };
        _context.Quizzes.Add(quiz);
        _context.SaveChanges();
        return quiz;
    }

    private async Task<(CourseCopy Result, Course Course)> CopyAsync(string userId = Owner)
    {
        // A fresh state, as in a request of its own
        _context.ChangeTracker.Clear();
        var result = await Service().CopyAsync(_course.Id, TestViewers.Teacher(userId));
        Assert.True(result.Succeeded, result.Message);
        _context.ChangeTracker.Clear();
        var course = await _context.Courses.AsNoTracking()
            .Include(c => c.Members).Include(c => c.Announcements).Include(c => c.Categories).Include(c => c.GradeLevels)
            .Include(c => c.Topics.OrderBy(t => t.Order)).ThenInclude(t => t.Items.OrderBy(i => i.Order)).ThenInclude(i => i.Resource).ThenInclude(r => r!.File)
            .SingleAsync(c => c.Id == result.Value!.CourseId);
        return (result.Value!, course);
    }

    [Theory]
    [InlineData(Owner)]
    [InlineData(CoTeacher)]
    public async Task TheCopy_IsAPrivateCourseOfTheOneWhoCopies_WithoutTheStudentsAndTheCode(string userId)
    {
        var (result, copy) = await CopyAsync(userId);

        Assert.NotEqual(_course.Id, copy.Id);
        Assert.Equal("Копие на Дроби", copy.Title);
        Assert.Equal(result.Title, copy.Title);
        Assert.Equal((userId, CourseAccess.Private, null), (copy.OwnerId, copy.Access, copy.EnrollCode));
        Assert.Equal(("**Описание**", _license.Id, true), (copy.Description, copy.LicenseId!.Value, copy.RequireApproval));
        Assert.True(copy.CreatedOn > DateTime.UtcNow.AddMinutes(-1));
        Assert.Empty(copy.Members);
        Assert.Empty(copy.Announcements);
        Assert.Equal(_math.Id, Assert.Single(copy.Categories).Id);
        Assert.Equal(_fifth.Id, Assert.Single(copy.GradeLevels).Id);
        Assert.Equal(new[] { "Новини", "Събиране" }, copy.Topics.Select(t => t.Title));
        Assert.Equal(new[] { true, false }, copy.Topics.Select(t => t.IsAnnouncements));
        Assert.Equal("Накратко", copy.Topics.Last().Summary);

        // The original stays as it was
        var original = await _context.Courses.Include(c => c.Members).Include(c => c.Topics).SingleAsync(c => c.Id == _course.Id);
        Assert.Equal((2, 2, "ABCDEFGH"), (original.Members.Count, original.Topics.Count, original.EnrollCode));
    }

    [Fact]
    public async Task OwnMaterials_AreCopied_AndCatalogOnes_StayLinks()
    {
        var own = AddResource("own");
        var catalog = AddResource("catalog", own: false);
        AddItem(own, note: "Прочетете");
        AddItem(catalog, hidden: true);

        var (result, copy) = await CopyAsync(CoTeacher);

        var items = copy.Topics.Last().Items.ToList();
        Assert.Equal(2, items.Count);
        var copied = items[0].Resource!;
        Assert.NotEqual(own.Id, copied.Id);
        Assert.Equal((copy.Id, CoTeacher, "own", own.Url, own.NormalizedUrl), (copied.CourseId!.Value, copied.OwnerId, copied.Title, copied.Url, copied.NormalizedUrl));
        Assert.Equal(("Автор", "Източник", "Описание", _license.Id), (copied.Author, copied.Source, copied.Description, copied.LicenseId!.Value));
        Assert.Equal(("Прочетете", false), (items[0].Note, items[0].IsHidden));
        Assert.Equal((catalog.Id, true), (items[1].ResourceId!.Value, items[1].IsHidden));
        Assert.Equal(3, await _context.Resources.CountAsync());
        Assert.Equal(1, await _context.Resources.CountAsync(r => r.Id == copied.Id && r.Categories.Any() && r.GradeLevels.Any()));
        Assert.Equal((0, 0), (result.MissingFiles.Count, result.Unavailable));
    }

    [Fact]
    public async Task AMaterialInTwoTopics_IsCopiedOnce_AndOneOutsideTheTopics_IsCopiedToo()
    {
        var own = AddResource("twice");
        AddResource("aside");
        AddItem(own);
        var second = new CourseTopic { CourseId = _course.Id, Order = 3, Title = "Преговор" };
        second.Items.Add(new CourseItem { Order = 1, ResourceId = own.Id });
        _context.CourseTopics.Add(second);
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync();

        Assert.Equal(2, await _context.Resources.CountAsync(r => r.CourseId == copy.Id));
        Assert.Single(copy.Topics.SelectMany(t => t.Items).Select(i => i.ResourceId).Distinct());
    }

    [Fact]
    public async Task Files_AndCovers_GetKeysOfTheirOwn()
    {
        AddItem(AddUpload("book", cover: true));

        var (_, copy) = await CopyAsync();

        var file = copy.Topics.Last().Items.Single().Resource!.File!;
        Assert.Matches("^resources/[0-9a-f]{32}\\.pdf$", file.StorageKey);
        Assert.Matches("^covers/[0-9a-f]{32}\\.jpg$", file.CoverKey);
        Assert.Equal(("book.pdf", "application/pdf", 3L, "abc", "image/jpeg"),
            (file.FileName, file.ContentType, file.SizeBytes, file.Sha256, file.CoverContentType));
        Assert.Equal(new byte[] { 1, 2, 3 }, _storage.Files[file.StorageKey]);
        Assert.Equal(new byte[] { 9 }, _storage.Files[file.CoverKey!]);

        // Deleting the old course leaves the copy whole
        await new CourseService(_context, _storage).DeleteAsync(_course.Id, TestViewers.Teacher(Owner));
        Assert.Equal(new[] { file.CoverKey!, file.StorageKey }, _storage.Files.Keys.Order());
    }

    [Fact]
    public async Task AFileThatIsGone_LeavesItsMaterialOut_AndNamesIt()
    {
        AddItem(AddUpload("gone"));
        AddItem(AddResource("own"));
        _storage.Files.Clear();

        var (result, copy) = await CopyAsync();

        Assert.Equal(new[] { "gone" }, result.MissingFiles);
        var item = Assert.Single(copy.Topics.Last().Items);
        Assert.Equal(("own", 1), (item.Resource!.Title, item.Order));
    }

    [Fact]
    public async Task ChosenPictures_GetKeysOfTheirOwn_AndGoWithTheirCourse()
    {
        var own = AddResource("own");
        (own.PictureKey, own.PictureContentType) = ("pictures/own.jpg", "image/jpeg");
        _storage.Files["pictures/own.jpg"] = new byte[] { 5 };
        AddItem(own);

        var (_, copy) = await CopyAsync();

        var copied = copy.Topics.Last().Items.Single().Resource!;
        Assert.Matches("^pictures/[0-9a-f]{32}\\.jpg$", copied.PictureKey);
        Assert.Equal("image/jpeg", copied.PictureContentType);
        await new CourseService(_context, _storage).DeleteAsync(_course.Id, TestViewers.Teacher(Owner));
        Assert.Equal(new[] { copied.PictureKey! }, _storage.Files.Keys);
    }

    [Fact]
    public async Task ACoverThatIsGone_DoesNotStopTheFile()
    {
        AddItem(AddUpload("book", cover: true));
        _storage.Files.Remove("covers/book.jpg");

        var (_, copy) = await CopyAsync();

        var file = copy.Topics.Last().Items.Single().Resource!.File!;
        Assert.Equal((null, null), (file.CoverKey, file.CoverContentType));
    }

    [Fact]
    public async Task LessonSteps_PointToTheCopies_AndToTheCatalog()
    {
        var lesson = AddResource("lesson", kind: ResourceKind.Lesson);
        var own = AddResource("own");
        var catalog = AddResource("catalog", own: false);
        var quiz = AddQuiz(own: false);
        _context.LessonItems.AddRange(
            new LessonItem { LessonId = lesson.Id, Order = 1, ResourceId = own.Id, Note = "Първо" },
            new LessonItem { LessonId = lesson.Id, Order = 2, ResourceId = catalog.Id },
            new LessonItem { LessonId = lesson.Id, Order = 3, QuizId = quiz.Id });
        AddItem(lesson);

        var (_, copy) = await CopyAsync();

        var copiedLesson = copy.Topics.Last().Items.Single().ResourceId;
        var steps = await _context.LessonItems.Include(s => s.Resource).Where(s => s.LessonId == copiedLesson).OrderBy(s => s.Order).ToListAsync();
        Assert.Equal(3, steps.Count);
        Assert.Equal((copy.Id, "own", "Първо"), (steps[0].Resource!.CourseId!.Value, steps[0].Resource!.Title, steps[0].Note));
        Assert.Equal((catalog.Id, quiz.Id), (steps[1].ResourceId!.Value, steps[2].QuizId!.Value));
        Assert.Equal(3, await _context.LessonItems.CountAsync(s => s.LessonId == lesson.Id));
    }

    [Fact]
    public async Task ACatalogResourceTheViewerMayNotSee_IsLeftOut_AndTheOrderHasNoGap()
    {
        AddItem(AddResource("hidden", own: false, owner: Owner, audience: ResourceAudience.None));
        AddItem(AddResource("own"));

        var (result, copy) = await CopyAsync(CoTeacher);

        Assert.Equal(1, result.Unavailable);
        var item = Assert.Single(copy.Topics.Last().Items);
        Assert.Equal(("own", 1), (item.Resource!.Title, item.Order));
    }

    [Fact]
    public async Task WhatWaitedForAChosenTime_IsHiddenInTheCopy()
    {
        AddItem(AddResource("later"), from: DateTime.UtcNow.AddDays(3));
        AddItem(AddResource("now"));
        _topic.VisibleFrom = DateTime.UtcNow.AddDays(-3);
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync();

        var topic = copy.Topics.Last();
        Assert.Equal((true, null), (topic.IsHidden, topic.VisibleFrom));
        Assert.Equal(new[] { true, false }, topic.Items.Select(i => i.IsHidden));
        Assert.All(topic.Items, i => Assert.Null(i.VisibleFrom));
        Assert.False(copy.Topics.First().IsHidden);
    }

    [Fact]
    public async Task ALongTitle_IsCut_AndAnArchivedCourse_IsCopiedAsAnActiveOne()
    {
        _course.Title = new string('а', Course.MaxTitleLength);
        _course.ArchivedOn = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync();

        Assert.True(copy.Title.Length <= Course.MaxTitleLength);
        Assert.StartsWith("Копие на аа", copy.Title);
        Assert.Null(copy.ArchivedOn);
    }

    [Fact]
    public async Task ACopyOfACopy_KeepsTheTitle()
    {
        _course.Title = "Копие на Дроби";
        await _context.SaveChangesAsync();

        Assert.Equal("Копие на Дроби", (await CopyAsync()).Result.Title);
    }

    // ---------- Practices, exams and assignments ----------

    private Question AddQuestion(Quiz? quiz = null, Section? section = null, string text = "Колко е 1/2 + 1/2?")
    {
        var question = new Question
        {
            Text = text, TextFormat = TextFormat.Markdown, Type = QuestionType.ShortAnswer, Points = 3, CaseSensitive = true,
            Statement = "Условие", CodeLanguage = "python3", AllOrNothing = false, CheckPenaltyPercent = 25, AnswerPreload = "x = 1",
            Order = 4, QuizId = quiz?.Id, SectionId = section?.Id
        };
        question.Options.Add(new AnswerOption { Text = "1", Fraction = 100, MatchText = "едно", Tolerance = 0.5m, Order = 1 });
        question.TestCases.Add(new CodeTestCase { Stdin = "2", Expected = "4", IsExample = true, IsHidden = true, Weight = 2, Order = 1 });
        _context.Questions.Add(question);
        _context.SaveChanges();
        return question;
    }

    private void AddImage(Question question, int number, bool stored = true)
    {
        var key = $"questions/{question.Id}-{number}.png";
        question.Images.Add(new QuestionImage
        {
            Number = number, StorageKey = key, FileName = "схема.png", ContentType = "image/png", SizeBytes = 2, AltText = "Схема"
        });
        if (stored)
        {
            _storage.Files[key] = new byte[] { 7, 7 };
        }

        _context.SaveChanges();
    }

    private Section AddSection(string owner)
    {
        var section = new Section { Name = "Банка на " + owner, OwnerId = owner, CreatedOn = DateTime.UtcNow };
        _context.Sections.Add(section);
        _context.SaveChanges();
        return section;
    }

    private void AddQuizItem(Quiz quiz, Question? question = null, Section? section = null)
    {
        _context.QuizItems.Add(new QuizItem
        {
            QuizId = quiz.Id, Order = 1, QuestionId = question?.Id, SectionId = section?.Id, PickCount = section == null ? null : 5,
            Kind = section == null ? QuizItemKind.FixedQuestion : QuizItemKind.RandomFromSection
        });
        _context.SaveChanges();
    }

    private ExamAssignment AddExam(Quiz quiz, GradeScale? scale = null, SchoolClass? schoolClass = null, bool inTopic = true)
    {
        var exam = new ExamAssignment
        {
            QuizId = quiz.Id, CourseId = schoolClass == null ? _course.Id : null, SchoolClass = schoolClass, Code = "OLD" + quiz.Id,
            TimeLimitMinutes = 30, MaxLeaves = 2, CodeHints = false, OneQuestionPerPage = false, IsOpen = true, ResultsReleased = true,
            GradingMethod = GradingMethod.Thresholds, GradeScale = scale, CreatedOn = DateTime.UtcNow.AddYears(-1)
        };
        exam.Attempts.Add(new QuizAttempt { QuizId = quiz.Id, StudentName = "Ива", UserId = Student, Token = Guid.NewGuid(), StartedOn = DateTime.UtcNow });
        _context.ExamAssignments.Add(exam);
        _context.SaveChanges();
        if (inTopic)
        {
            _context.CourseItems.Add(new CourseItem { TopicId = _topic.Id, Order = _context.CourseItems.Count() + 1, ExamAssignmentId = exam.Id });
            _context.SaveChanges();
        }

        return exam;
    }

    private Assignment AddAssignment(GradeScale? scale = null)
    {
        var assignment = new Assignment
        {
            CourseId = _course.Id, Title = "Проект", Instructions = "Направете", DueOn = DateTime.UtcNow.AddMonths(-6), AllowLate = false,
            AcceptsText = false, AcceptsFiles = true, MaxPoints = 25, HasGrade = true, GradingMethod = GradingMethod.TimesSix,
            GradeScale = scale, IsOpen = false, CreatedOn = DateTime.UtcNow.AddYears(-1)
        };
        assignment.Files.Add(new AssignmentFile { StorageKey = "assignments/a.pdf", FileName = "условие.pdf", SizeBytes = 3, UploadedOn = DateTime.UtcNow });
        assignment.Submissions.Add(new AssignmentSubmission { UserId = Student, Number = 1, Status = SubmissionStatus.Submitted, Text = "Готово", SubmittedOn = DateTime.UtcNow });
        _storage.Files["assignments/a.pdf"] = new byte[] { 1, 2, 3 };
        _context.Assignments.Add(assignment);
        _context.SaveChanges();
        _context.CourseItems.Add(new CourseItem { TopicId = _topic.Id, Order = _context.CourseItems.Count() + 1, AssignmentId = assignment.Id });
        _context.SaveChanges();
        return assignment;
    }

    private static GradeScale Scale(string owner, string name = "Строга", decimal three = 40) =>
        new() { Name = name, OwnerId = owner, Three = three, Four = 60, Five = 75, Six = 90, CreatedOn = DateTime.UtcNow };

    // Every column of the row except the keys and the named ones: a column added later must be copied too, or named here
    private void AssertSameColumns<T>(T original, T copy, params string[] except) where T : class
    {
        foreach (var property in _context.Model.FindEntityType(typeof(T))!.GetProperties())
        {
            if (!property.IsKey() && !property.IsForeignKey() && !except.Contains(property.Name))
            {
                Assert.True(Equals(property.PropertyInfo!.GetValue(original), property.PropertyInfo.GetValue(copy)),
                    $"{typeof(T).Name}.{property.Name} is not copied");
            }
        }
    }

    private Task<Quiz> LoadQuizAsync(System.Linq.Expressions.Expression<Func<Quiz, bool>> where) => _context.Quizzes.AsNoTracking()
        .Include(q => q.Questions).ThenInclude(q => q.Options).Include(q => q.Questions).ThenInclude(q => q.TestCases)
        .Include(q => q.Items).ThenInclude(i => i.Question).ThenInclude(q => q!.Section)
        .SingleAsync(where);

    [Fact]
    public async Task APractice_IsCopiedWithItsQuestionsAndPictures()
    {
        var quiz = AddQuiz(own: true);
        (quiz.Description, quiz.TimeLimitMinutes, quiz.MaxLeaves) = ("Преговор", 15, 3);
        (quiz.ShuffleQuestions, quiz.ShuffleOptions, quiz.OneQuestionPerPage) = (false, false, false);
        AddImage(AddQuestion(quiz), 1);
        AddItem(quiz: quiz, note: "До петък");

        var (result, course) = await CopyAsync(CoTeacher);

        var original = await LoadQuizAsync(q => q.Id == quiz.Id);
        var copy = await LoadQuizAsync(q => q.CourseId == course.Id);
        Assert.Equal((CoTeacher, copy.Id), (copy.OwnerId, course.Topics.Last().Items.Single().QuizId!.Value));
        AssertSameColumns(original, copy, nameof(Quiz.CreatedOn));
        var (before, after) = (original.Questions.Single(), copy.Questions.Single());
        AssertSameColumns(before, after);
        AssertSameColumns(before.Options.Single(), after.Options.Single());
        AssertSameColumns(before.TestCases.Single(), after.TestCases.Single());
        var image = after.Images.Single();
        AssertSameColumns(before.Images.Single(), image, nameof(QuestionImage.StorageKey));
        Assert.Matches("^questions/[0-9a-f]{32}\\.png$", image.StorageKey);
        Assert.Equal(new byte[] { 7, 7 }, _storage.Files[image.StorageKey]);
        Assert.Empty(result.MissingFiles);
    }

    [Fact]
    public async Task APictureThatIsGone_IsNamed_AndItsMarkerGoes()
    {
        var question = AddQuestion(AddQuiz(own: true), text: "Вижте [[img:1]] и [[img:2]]");
        AddImage(question, 1, stored: false);
        AddImage(question, 2);

        var (result, course) = await CopyAsync();

        Assert.Contains("Упражнение", Assert.Single(result.MissingFiles));
        var copy = (await LoadQuizAsync(q => q.CourseId == course.Id)).Questions.Single();
        Assert.DoesNotContain("[[img:1]]", copy.Text);
        Assert.Contains("[[img:2]]", copy.Text);
        Assert.Equal(2, copy.Images.Single().Number);
    }

    [Fact]
    public async Task OnesOwnBank_StaysLinked()
    {
        var quiz = AddQuiz(own: true);
        var section = AddSection(Owner);
        var question = AddQuestion(section: section);
        AddQuizItem(quiz, question);
        AddQuizItem(quiz, section: section);

        var (result, course) = await CopyAsync();

        var items = (await LoadQuizAsync(q => q.CourseId == course.Id)).Items.OrderBy(i => i.Id).ToList();
        Assert.Equal(new int?[] { question.Id, null }, items.Select(i => i.QuestionId));
        Assert.Equal((section.Id, 5, QuizItemKind.RandomFromSection), (items[1].SectionId!.Value, items[1].PickCount!.Value, items[1].Kind));
        Assert.Equal(1, await _context.Questions.CountAsync());
        Assert.Null(result.BankSection);
        Assert.Empty(result.SkippedDraws);
    }

    [Fact]
    public async Task AnotherTeachersBank_IsNotOpened_ItsPickedQuestionsAreCopiedOnce_AndItsDrawsAreLeftOut()
    {
        var section = AddSection(Owner);
        var question = AddQuestion(section: section);
        AddQuestion(section: section, text: "Таен въпрос от банката");
        var first = AddQuiz(own: true);
        AddQuizItem(first, question);
        AddQuizItem(first, section: section);
        AddQuizItem(AddQuiz(own: true), question);
        var onlyDraws = AddQuiz(own: true);
        onlyDraws.Title = "Само случайни";
        AddQuizItem(onlyDraws, section: section);

        var (result, course) = await CopyAsync(CoTeacher);

        var newSection = await _context.Sections.Include(s => s.Questions).ThenInclude(q => q.Options)
            .Include(s => s.Categories).SingleAsync(s => s.OwnerId == CoTeacher);
        Assert.Equal(("Въпроси от „Дроби“", result.BankSection), (newSection.Name, newSection.Name));
        Assert.Equal(question.Text, Assert.Single(newSection.Questions).Text);
        Assert.Single(newSection.Questions.Single().Options);
        Assert.Single(newSection.Categories);

        var items = await _context.QuizItems.Where(i => i.Quiz.CourseId == course.Id).ToListAsync();
        Assert.Equal(2, items.Count);
        Assert.All(items, i => Assert.Equal((newSection.Questions.Single().Id, null), (i.QuestionId, i.SectionId)));
        Assert.Equal(new[] { "Упражнение", "Само случайни" }, result.SkippedDraws);
        Assert.False((await _context.Quizzes.SingleAsync(q => q.CourseId == course.Id && q.Title == "Само случайни")).IsPublished);
    }

    [Fact]
    public async Task AnExam_GetsANewCode_IsClosed_AndHasNoResults()
    {
        var quiz = AddQuiz(own: true);
        var exam = AddExam(quiz, Scale(Owner));
        var second = AddExam(AddQuiz(own: true), inTopic: false);

        var (_, course) = await CopyAsync();

        var copies = await _context.ExamAssignments.AsNoTracking().Include(e => e.Quiz).Include(e => e.Attempts)
            .Where(e => e.CourseId == course.Id).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, copies.Count);
        var copy = copies.Single(e => e.Id == course.Topics.Last().Items.Single().ExamAssignmentId);
        AssertSameColumns(exam, copy, nameof(ExamAssignment.Code), nameof(ExamAssignment.IsOpen),
            nameof(ExamAssignment.ResultsReleased), nameof(ExamAssignment.CreatedOn));
        Assert.Equal((course.Id, course.Id, exam.GradeScaleId), (copy.CourseId!.Value, copy.Quiz.CourseId!.Value, copy.GradeScaleId));
        Assert.All(copies, e => Assert.Equal((false, false, 0, 6), (e.IsOpen, e.ResultsReleased, e.Attempts.Count, e.Code.Length)));
        Assert.Equal(4, new[] { exam.Code, second.Code }.Concat(copies.Select(e => e.Code)).Distinct().Count());
        Assert.True((await _context.ExamAssignments.SingleAsync(e => e.Id == exam.Id)).IsOpen);
    }

    [Theory]
    [InlineData(Owner, false)]
    [InlineData(CoTeacher, true)]
    public async Task AnExamOnACatalogQuiz_KeepsOnesOwnQuiz_AndCopiesAnotherTeachers(string userId, bool copied)
    {
        var quiz = AddQuiz(own: false);
        AddQuestion(quiz);
        AddExam(quiz);

        var (_, course) = await CopyAsync(userId);

        var exam = await _context.ExamAssignments.Include(e => e.Quiz).ThenInclude(q => q.Questions).SingleAsync(e => e.CourseId == course.Id);
        Assert.Equal(copied, exam.QuizId != quiz.Id);
        Assert.Equal(copied ? course.Id : null, exam.Quiz.CourseId);
        Assert.Equal(userId, exam.Quiz.OwnerId);
        Assert.Single(exam.Quiz.Questions);
    }

    [Fact]
    public async Task AnExamOfASchoolClass_StaysWithTheClass()
    {
        AddExam(AddQuiz(own: false), schoolClass: new SchoolClass { Name = "5а", OwnerId = Owner });

        var (result, course) = await CopyAsync();

        Assert.Equal((1, 0), (result.ClassExams, result.Unavailable));
        Assert.Empty(course.Topics.Last().Items);
        Assert.Equal(1, await _context.ExamAssignments.CountAsync());
    }

    [Fact]
    public async Task AnAssignment_IsOpen_WithoutADeadlineAndWithoutTheStudentsWork()
    {
        var original = AddAssignment();

        var (_, course) = await CopyAsync();

        var copy = await _context.Assignments.Include(a => a.Files).Include(a => a.Submissions).SingleAsync(a => a.CourseId == course.Id);
        Assert.Equal(copy.Id, course.Topics.Last().Items.Single().AssignmentId);
        AssertSameColumns(original, copy, nameof(Assignment.DueOn), nameof(Assignment.IsOpen), nameof(Assignment.CreatedOn));
        Assert.Equal((null, true, 0), (copy.DueOn, copy.IsOpen, copy.Submissions.Count));
        var file = copy.Files.Single();
        AssertSameColumns(original.Files.Single(), file, nameof(AssignmentFile.StorageKey), nameof(AssignmentFile.UploadedOn));
        Assert.Matches("^assignments/[0-9a-f]{32}\\.pdf$", file.StorageKey);
        Assert.Equal(new byte[] { 1, 2, 3 }, _storage.Files[file.StorageKey]);
    }

    [Fact]
    public async Task AnAssignmentsFileThatIsGone_IsNamed()
    {
        AddAssignment();
        _storage.Files.Clear();

        var (result, course) = await CopyAsync();

        Assert.Equal(new[] { "„условие.pdf“ към заданието „Проект“" }, result.MissingFiles);
        Assert.Empty((await _context.Assignments.Include(a => a.Files).SingleAsync(a => a.CourseId == course.Id)).Files);
    }

    [Fact]
    public async Task AnotherTeachersScale_IsCopiedOnce_UnderAFreeName()
    {
        _context.GradeScales.Add(Scale(CoTeacher, "СТРОГА", three: 35));
        var scale = Scale(Owner);
        AddExam(AddQuiz(own: true), scale);
        AddAssignment(scale);

        var (_, course) = await CopyAsync(CoTeacher);

        var copy = await _context.GradeScales.SingleAsync(s => s.OwnerId == CoTeacher && s.Three == 40);
        Assert.Equal("Строга (2)", copy.Name);
        AssertSameColumns(scale, copy, nameof(GradeScale.Name), nameof(GradeScale.CreatedOn));
        Assert.Equal(copy.Id, (await _context.ExamAssignments.SingleAsync(e => e.CourseId == course.Id)).GradeScaleId);
        Assert.Equal(copy.Id, (await _context.Assignments.SingleAsync(a => a.CourseId == course.Id)).GradeScaleId);
    }

    [Fact]
    public async Task AScaleLikeOneOfTheCopiers_IsNotRepeated()
    {
        var own = Scale(CoTeacher, "Моята");
        _context.GradeScales.Add(own);
        AddExam(AddQuiz(own: true), Scale(Owner));

        var (_, course) = await CopyAsync(CoTeacher);

        Assert.Equal(own.Id, (await _context.ExamAssignments.SingleAsync(e => e.CourseId == course.Id)).GradeScaleId);
        Assert.Equal(2, await _context.GradeScales.CountAsync());
    }

    [Fact]
    public async Task StepsOfALesson_PointToTheCopiedPracticeAndExam()
    {
        var lesson = AddResource("lesson", kind: ResourceKind.Lesson);
        var quiz = AddQuiz(own: true);
        var exam = AddExam(quiz, inTopic: false);
        _context.LessonItems.AddRange(
            new LessonItem { LessonId = lesson.Id, Order = 1, QuizId = quiz.Id },
            new LessonItem { LessonId = lesson.Id, Order = 2, ExamAssignmentId = exam.Id });
        AddItem(lesson);

        var (_, course) = await CopyAsync();

        var steps = await _context.LessonItems.Include(s => s.Quiz).Include(s => s.ExamAssignment)
            .Where(s => s.LessonId == course.Topics.Last().Items.Single().ResourceId).OrderBy(s => s.Order).ToListAsync();
        Assert.Equal(new int?[] { course.Id, course.Id }, new[] { steps[0].Quiz!.CourseId, steps[1].ExamAssignment!.CourseId });
    }

    [Fact]
    public async Task TheColumnsOfMaterialsTopicsAndItems_AreCopied()
    {
        var original = AddUpload("book", cover: true);
        var item = AddItem(original, note: "Стр. 5");

        var (_, course) = await CopyAsync();

        var copied = course.Topics.Last().Items.Single();
        AssertSameColumns(original, copied.Resource!, nameof(Resource.CreatedOn));
        AssertSameColumns(original.File!, copied.Resource!.File!, nameof(ResourceFile.StorageKey), nameof(ResourceFile.CoverKey), nameof(ResourceFile.UploadedOn));
        AssertSameColumns(item, copied);
        AssertSameColumns(_topic, course.Topics.Last());
        AssertSameColumns(_course, course, nameof(Course.Title), nameof(Course.Access), nameof(Course.EnrollCode), nameof(Course.CreatedOn));
    }

    // ---------- Another teacher ----------

    private const string Stranger = "stranger";

    private void AllowCopying()
    {
        _license.AllowsCopying = true;
        _context.SaveChanges();
    }

    [Fact]
    public async Task AnotherTeacher_GetsOnlyWhatEverybodySees()
    {
        AllowCopying();
        AddItem(AddResource("shown"));
        AddItem(AddResource("hidden"), hidden: true);
        AddItem(AddResource("later"), from: DateTime.UtcNow.AddDays(1));
        AddItem(AddResource("already"), from: DateTime.UtcNow.AddDays(-1));
        AddItem(AddResource("teachers", own: false, audience: ResourceAudience.Students));
        AddItem(AddResource("catalog", own: false));
        AddResource("aside");
        var practice = AddQuiz(own: true);
        AddQuestion(practice);
        AddItem(quiz: practice);
        var draft = AddQuiz(own: true);
        draft.IsPublished = false;
        AddItem(quiz: draft);
        AddExam(AddQuiz(own: true));
        AddAssignment();
        _context.CourseTopics.Add(new CourseTopic { CourseId = _course.Id, Order = 3, Title = "Скрита", IsHidden = true });
        await _context.SaveChangesAsync();

        var (result, copy) = await CopyAsync(Stranger);

        Assert.Equal(new[] { "Новини", "Събиране" }, copy.Topics.Select(t => t.Title));
        var items = copy.Topics.Last().Items.ToList();
        Assert.Equal(new[] { "shown", "already", "catalog", null }, items.Select(i => i.Resource?.Title));
        Assert.Equal(new[] { 1, 2, 3, 4 }, items.Select(i => i.Order));
        Assert.All(items, i => Assert.False(i.IsHidden));
        Assert.Equal(2, await _context.Resources.CountAsync(r => r.CourseId == copy.Id));
        var quiz = await _context.Quizzes.SingleAsync(q => q.CourseId == copy.Id);
        Assert.Equal((Stranger, true), (quiz.OwnerId, quiz.IsPublished));
        Assert.False(await _context.ExamAssignments.AnyAsync(e => e.CourseId == copy.Id));
        Assert.False(await _context.Assignments.AnyAsync(a => a.CourseId == copy.Id));
        // The numbers would tell what the course hides
        Assert.Equal((0, 0), (result.Unavailable, result.ClassExams));
        Assert.Equal((Stranger, CourseAccess.Private, _license.Id), (copy.OwnerId, copy.Access, copy.LicenseId!.Value));
    }

    [Fact]
    public async Task AStepOfAShownLesson_GoesAlong()
    {
        AllowCopying();
        var lesson = AddResource("lesson", kind: ResourceKind.Lesson);
        var step = AddResource("step");
        var quiz = AddQuiz(own: true);
        _context.LessonItems.AddRange(
            new LessonItem { LessonId = lesson.Id, Order = 1, ResourceId = step.Id },
            new LessonItem { LessonId = lesson.Id, Order = 2, QuizId = quiz.Id },
            new LessonItem { LessonId = lesson.Id, Order = 3, ExamAssignmentId = AddExam(quiz, inTopic: false).Id });
        AddItem(lesson);

        var (_, copy) = await CopyAsync(Stranger);

        var steps = await _context.LessonItems.Include(s => s.Resource).Include(s => s.Quiz)
            .Where(s => s.LessonId == copy.Topics.Last().Items.Single().ResourceId).OrderBy(s => s.Order).ToListAsync();
        Assert.Equal(2, steps.Count);
        Assert.Equal((copy.Id, copy.Id), (steps[0].Resource!.CourseId!.Value, steps[1].Quiz!.CourseId!.Value));
    }

    [Fact]
    public async Task AFileUnderAStricterLicense_IsLeftOutAndNamed_ButALinkGoesAlong()
    {
        AllowCopying();
        var strict = new License { Name = "С разрешение" };
        var (file, unlicensed, link) = (AddUpload("strict"), AddUpload("none"), AddResource("link"));
        (file.License, unlicensed.LicenseId, link.License) = (strict, null, strict);
        AddItem(file);
        AddItem(unlicensed);
        AddItem(link);

        var (result, copy) = await CopyAsync(Stranger);

        Assert.Equal(new[] { "strict", "none" }, result.NotAllowed);
        Assert.Equal("link", Assert.Single(copy.Topics.Last().Items).Resource!.Title);
        Assert.Equal(2, _storage.Files.Count);

        // The course's own teachers are not stopped by it
        Assert.Empty((await CopyAsync(CoTeacher)).Result.NotAllowed);
    }

    [Fact]
    public async Task AChosenPicture_GoesToAnotherTeacher_OnlyIfItsLicenseAllowsIt_AndALostOneStopsNothing()
    {
        AllowCopying();
        var (free, strict, lost) = (AddResource("free"), AddResource("strict"), AddResource("lost"));
        foreach (var resource in new[] { free, strict, lost })
        {
            (resource.PictureKey, resource.PictureContentType) = ($"pictures/{resource.Title}.png", "image/png");
            resource.License = _license;
            AddItem(resource);
        }
        strict.License = new License { Name = "С разрешение" };
        // Found on another site: free by its own license, and it keeps its credit
        var found = AddResource("found");
        (found.PictureKey, found.PictureContentType, found.License) = ("pictures/found.png", "image/png", strict.License);
        found.PictureCredit = new PictureCredit("Ана", "CC BY 4.0", null, "https://commons.wikimedia.org/wiki/File:A.jpg");
        AddItem(found);
        _storage.Files["pictures/found.png"] = new byte[] { 3 };
        _storage.Files["pictures/free.png"] = new byte[] { 1 };
        _storage.Files["pictures/strict.png"] = new byte[] { 2 };
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync(Stranger);

        var copied = copy.Topics.Last().Items.Select(i => i.Resource!).ToList();
        Assert.Equal(new[] { true, false, false, true }, copied.Select(r => r.PictureKey != null));
        Assert.Equal(new[] { true, false, false, true }, copied.Select(r => r.PictureContentType != null));
        Assert.Equal(found.PictureCredit, copied.Last().PictureCredit);
        Assert.Equal(5, _storage.Files.Count);
    }

    [Fact]
    public async Task ThePictureOfAVideo_IsNotCopied_ItIsTakenAnew()
    {
        var video = AddResource("video");
        (video.PictureKey, video.PictureContentType) = ("pictures/video.jpg", "image/jpeg");
        video.PictureCredit = new PictureCredit("Канал", PictureCredit.YouTube, null, PictureCredit.YouTubeVideoPrefix + "videoAAAA01");
        AddItem(video);
        _storage.Files["pictures/video.jpg"] = new byte[] { 3 };
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync();

        var copied = copy.Topics.Last().Items.Single().Resource!;
        Assert.NotEqual(video.Id, copied.Id);
        Assert.Equal((null, null, null), (copied.PictureKey, copied.PictureContentType, copied.PictureCredit));
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task AHiddenAnnouncementsTopic_IsReplacedByAnEmptyOne()
    {
        AllowCopying();
        var announcements = _course.Topics.Single(t => t.IsAnnouncements);
        (announcements.IsHidden, announcements.Title, announcements.Summary) = (true, "Тайни новини", "Не за всички");
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync(Stranger);

        var topic = copy.Topics.Single(t => t.IsAnnouncements);
        Assert.Equal((CourseTopic.AnnouncementsTitle, null, false, 1), (topic.Title, topic.Summary, topic.IsHidden, topic.Order));
    }

    [Fact]
    public async Task ACourseThatIsNotPublic_OrWhoseLicenseDoesNotAllowIt_IsRefused()
    {
        async Task<ServiceResult<CourseCopy>> TryAsync()
        {
            await _context.SaveChangesAsync();
            var preview = await Service().PreviewAsync(_course.Id, TestViewers.Teacher(Stranger));
            var copy = await Service().CopyAsync(_course.Id, TestViewers.Teacher(Stranger));
            Assert.Equal((copy.Error, copy.Message), (preview.Error, preview.Message));
            return copy;
        }

        var refused = await TryAsync();
        Assert.Equal(ServiceError.Forbidden, refused.Error);
        Assert.Contains("CC BY 4.0", refused.Message);

        _license.AllowsCopying = true;
        _course.Access = CourseAccess.Open;
        Assert.Contains("публичен", (await TryAsync()).Message);

        // A student of the course who is a teacher in the library is still another teacher
        _context.CourseMembers.Add(new CourseMember { CourseId = _course.Id, UserId = Stranger, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        _course.Access = CourseAccess.Private;
        Assert.Equal(ServiceError.Forbidden, (await TryAsync()).Error);

        _course.Access = CourseAccess.Public;
        _course.IsHiddenByAdmin = true;
        Assert.Equal(ServiceError.NotFound, (await TryAsync()).Error);

        _course.IsHiddenByAdmin = false;
        Assert.True((await TryAsync()).Succeeded);
    }

    [Fact]
    public async Task AnAdministratorWhoTeaches_CopiesAsAnyOtherTeacher()
    {
        AllowCopying();
        AddItem(AddResource("hidden"), hidden: true);
        AddItem(AddResource("only-me", own: false, audience: ResourceAudience.None));
        var viewer = new ResourceViewer("admin", ResourceAudience.Guests | ResourceAudience.Teachers, true);

        var copied = (await Service().CopyAsync(_course.Id, viewer)).Value!;

        Assert.False(await _context.CourseItems.AnyAsync(i => i.Topic.CourseId == copied.CourseId));
    }

    [Fact]
    public async Task TheCopyNamesTheOriginal_AndCopiesOfTheCopyKeepIt()
    {
        AllowCopying();

        var (_, foreign) = await CopyAsync(Stranger);
        Assert.Equal((_course.Id, "Дроби", Owner), (foreign.BasedOnCourseId!.Value, foreign.BasedOnTitle, foreign.BasedOnOwnerId));

        var again = (await Service().CopyAsync(foreign.Id, TestViewers.Teacher(Stranger))).Value!;
        var second = await _context.Courses.AsNoTracking().SingleAsync(c => c.Id == again.CourseId);
        Assert.Equal((_course.Id, "Дроби", Owner), (second.BasedOnCourseId!.Value, second.BasedOnTitle, second.BasedOnOwnerId));

        Assert.Equal(_course.Id, (await CopyAsync(CoTeacher)).Course.BasedOnCourseId);
        Assert.Null((await CopyAsync(Owner)).Course.BasedOnTitle);
    }

    [Fact]
    public async Task TheOrigin_IsALink_OnlyForThoseWhoMayOpenTheOriginal()
    {
        AllowCopying();
        _context.Users.Add(new ApplicationUser { Id = Owner, UserName = "o", FirstName = "Олга", LastName = "Учителска" });
        await _context.SaveChangesAsync();
        var (_, copy) = await CopyAsync(Stranger);
        var courses = new CourseService(_context);

        Assert.Equal(new CourseOrigin("Дроби", "Олга Учителска", _course.Id),
            (await courses.GetAsync(copy.Id, TestViewers.Teacher(Stranger)))!.BasedOn);

        (await _context.Courses.SingleAsync(c => c.Id == _course.Id)).Access = CourseAccess.Private;
        await _context.SaveChangesAsync();

        Assert.Equal(new CourseOrigin("Дроби", "Олга Учителска", null),
            (await courses.GetAsync(copy.Id, TestViewers.Teacher(Stranger)))!.BasedOn);
        Assert.Null((await courses.GetAsync(_course.Id, TestViewers.Teacher(Owner)))!.BasedOn);
    }

    [Fact]
    public async Task TheCoursePage_OffersCopying_ExactlyWhenTheCopyIsAllowed()
    {
        var courses = new CourseService(_context);
        async Task CheckAsync(bool expected, ResourceViewer viewer)
        {
            _context.ChangeTracker.Clear();
            Assert.Equal(expected, (await courses.GetAsync(_course.Id, viewer))!.CanCopy);
            Assert.Equal(expected, (await Service().PreviewAsync(_course.Id, viewer)).Succeeded);
        }

        await CheckAsync(true, TestViewers.Teacher(Owner));
        await CheckAsync(true, TestViewers.Teacher(CoTeacher));
        await CheckAsync(false, TestViewers.Teacher(Stranger));

        (await _context.Licenses.SingleAsync()).AllowsCopying = true;
        await _context.SaveChangesAsync();
        await CheckAsync(true, TestViewers.Teacher(Stranger));
        await CheckAsync(false, TestViewers.Student(Student));
        await CheckAsync(false, ResourceViewer.Anonymous);
        Assert.False((await courses.GetAsync(_course.Id, TestViewers.Teacher(Owner), new CoursePreview()))!.CanCopy);

        (await _context.Courses.SingleAsync()).ArchivedOn = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        await CheckAsync(true, TestViewers.Teacher(Owner));
    }

    [Fact]
    public async Task ThePreview_OffersArchiving_OnlyToWhoMayArchive_WhileItIsNotArchived()
    {
        AllowCopying();
        async Task<bool> CanArchiveAsync(string userId) =>
            (await Service().PreviewAsync(_course.Id, TestViewers.Teacher(userId))).Value!.CanArchive;

        Assert.True(await CanArchiveAsync(Owner));
        Assert.False(await CanArchiveAsync(CoTeacher));
        Assert.False(await CanArchiveAsync(Stranger));

        _course.ArchivedOn = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        Assert.False(await CanArchiveAsync(Owner));
    }

    // ---------- The preview ----------

    [Theory]
    [InlineData(CoTeacher, false)]
    [InlineData(Stranger, true)]
    public async Task ThePreview_SaysWhatTheCopyWillHave_AndWritesNothing(string userId, bool byOther)
    {
        AllowCopying();
        var strict = AddUpload("strict");
        strict.License = new License { Name = "С разрешение" };
        AddItem(strict);
        AddItem(AddUpload("book", cover: true));
        AddItem(AddUpload("gone"));
        _storage.Files.Remove("resources/gone.pdf");
        AddItem(AddResource("catalog", own: false));
        var quiz = AddQuiz(own: true);
        var section = AddSection(Owner);
        AddQuizItem(quiz, AddQuestion(section: section));
        AddQuizItem(quiz, section: section);
        AddItem(quiz: quiz);
        AddExam(quiz, Scale(Owner));
        AddAssignment();
        var files = _storage.Files.Keys.Order().ToList();
        _context.ChangeTracker.Clear();

        var preview = (await Service().PreviewAsync(_course.Id, TestViewers.Teacher(userId))).Value!;
        Assert.False(_context.ChangeTracker.HasChanges());
        Assert.Equal(files, _storage.Files.Keys.Order());
        Assert.Equal(1, await _context.Courses.CountAsync());

        var (result, copy) = await CopyAsync(userId);

        Assert.Equal((byOther, "Дроби", "CC BY 4.0"), (preview.ByOther, preview.SourceTitle, preview.LicenseName));
        var items = copy.Topics.SelectMany(t => t.Items).ToList();
        Assert.Equal((1, items.Count(i => i.ResourceId != null), items.Count(i => i.QuizId != null),
                items.Count(i => i.ExamAssignmentId != null), items.Count(i => i.AssignmentId != null)),
            (preview.Topics, preview.Materials, preview.Practices, preview.Exams, preview.Assignments));
        Assert.Equal(byOther ? (1, 2, 1, 0, 0) : (1, 3, 1, 1, 1),
            (preview.Topics, preview.Materials, preview.Practices, preview.Exams, preview.Assignments));
        Assert.Equal((result.Title, 0), (preview.Copy.Title, preview.Copy.CourseId));
        Assert.Equal(new[] { "gone" }, preview.Copy.MissingFiles);
        Assert.Equal(result.MissingFiles, preview.Copy.MissingFiles);
        Assert.Equal(result.NotAllowed, preview.Copy.NotAllowed);
        Assert.Equal(result.SkippedDraws, preview.Copy.SkippedDraws);
        Assert.Equal(result.BankSection, preview.Copy.BankSection);
    }

    [Fact]
    public async Task StudentsAndAdministrators_MayNotCopy()
    {
        var service = Service();

        async Task<ServiceError?> ErrorFor(ResourceViewer viewer) => (await service.CopyAsync(_course.Id, viewer)).Error;

        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Student(Student)));
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Teacher("stranger")));
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Administrator()));
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(ResourceViewer.Anonymous));
        // In the course as a teacher, but no longer a teacher in the library
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Student(CoTeacher)));

        _course.Access = CourseAccess.Private;
        await _context.SaveChangesAsync();
        Assert.Equal(ServiceError.NotFound, await ErrorFor(TestViewers.Teacher("stranger")));
        Assert.Equal(ServiceError.NotFound, (await service.CopyAsync(999, TestViewers.Teacher(Owner))).Error);
        Assert.Single(_context.Courses);
    }

    [Fact]
    public async Task AFailedCopy_LeavesNoCourseAndNoFiles()
    {
        AddItem(AddUpload("first", cover: true));
        AddItem(AddUpload("second"));
        var before = _storage.Files.Keys.Order().ToList();

        // The third write fails, after the first file and its cover are already stored
        await Assert.ThrowsAsync<IOException>(() =>
            Service(new FailingStorage(_storage, failOnSave: 3)).CopyAsync(_course.Id, TestViewers.Teacher(Owner)));

        Assert.Equal(before, _storage.Files.Keys.Order());
        _context.ChangeTracker.Clear();
        Assert.Single(_context.Courses);
        Assert.Equal(2, _context.Resources.Count());
    }

    private sealed class FailingStorage(InMemoryFileStorage inner, int failOnSave) : IFileStorage
    {
        private int _saves;

        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken = default) =>
            ++_saves == failOnSave ? throw new IOException("full") : inner.SaveAsync(key, content, cancellationToken);

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default) => inner.OpenReadAsync(key, cancellationToken);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => inner.DeleteAsync(key, cancellationToken);

        public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default) => inner.ExistsAsync(key, cancellationToken);
    }
}
