using System.Text;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Favorites;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>
/// A course's own content: made in a topic, seen only through the course (members, hidden topics and items),
/// never listed in the catalog, and deleted with the course.
/// </summary>
public class CourseContentTests
{
    private const string Owner = "owner";
    private const string CoTeacher = "co-teacher";
    private const string Student = "student";
    private const string Pending = "pending";
    private const string Stranger = "stranger";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly License _license = new() { Name = "CC BY 4.0" };
    private readonly Category _math = new() { Name = "Математика" };
    private readonly GradeLevel _fifth = new() { Number = 5 };

    public CourseContentTests()
    {
        _context.Licenses.Add(_license);
        _context.Categories.Add(_math);
        _context.GradeLevels.Add(_fifth);
        _context.SaveChanges();
    }

    private static ResourceViewer OwnerViewer => TestViewers.Teacher(Owner);
    private static ResourceViewer CoTeacherViewer => TestViewers.Teacher(CoTeacher);
    private static ResourceViewer StudentViewer => TestViewers.Student(Student);
    private static ResourceViewer PendingViewer => TestViewers.Student(Pending);
    private static ResourceViewer StrangerViewer => TestViewers.Teacher(Stranger);
    private static ResourceViewer StrangerStudentViewer => TestViewers.Student(Stranger);

    private Course AddCourse(CourseAccess access = CourseAccess.Private, bool archived = false, bool hiddenByAdmin = false)
    {
        var course = new Course
        {
            Title = "Курс",
            Access = access,
            OwnerId = Owner,
            LicenseId = access == CourseAccess.Private ? null : _license.Id,
            CreatedOn = DateTime.UtcNow,
            ArchivedOn = archived ? DateTime.UtcNow : null,
            IsHiddenByAdmin = hiddenByAdmin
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
        var topic = new CourseTopic
        {
            CourseId = course.Id,
            Title = "Тема",
            Order = _context.CourseTopics.Count(t => t.CourseId == course.Id) + 1,
            IsHidden = hidden
        };
        _context.CourseTopics.Add(topic);
        _context.SaveChanges();
        return topic;
    }

    private Resource AddResource(int? courseId = null, ResourceKind kind = ResourceKind.External, string owner = Owner,
        ResourceAudience audience = ResourceAudience.Everyone)
    {
        var resource = new Resource
        {
            Title = "Материал " + Guid.NewGuid().ToString("N")[..6],
            Author = "Автор",
            Url = "https://example.com/" + Guid.NewGuid(),
            Kind = kind,
            Audience = audience,
            OwnerId = owner,
            CourseId = courseId,
            LicenseId = _license.Id,
            CreatedOn = DateTime.UtcNow
        };
        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    private Quiz AddQuiz(int? courseId = null, string owner = Owner, bool published = true)
    {
        var quiz = new Quiz
        {
            Title = "Упражнение " + Guid.NewGuid().ToString("N")[..6],
            OwnerId = owner,
            IsPublished = published,
            Mode = QuizMode.Practice,
            CourseId = courseId,
            CreatedOn = DateTime.UtcNow
        };
        _context.Quizzes.Add(quiz);
        _context.SaveChanges();
        return quiz;
    }

    private CourseItem AddItem(CourseTopic topic, Resource? resource = null, Quiz? quiz = null, bool hidden = false)
    {
        var item = new CourseItem
        {
            TopicId = topic.Id,
            Order = _context.CourseItems.Count(i => i.TopicId == topic.Id) + 1,
            ResourceId = resource?.Id,
            QuizId = quiz?.Id,
            IsHidden = hidden
        };
        _context.CourseItems.Add(item);
        _context.SaveChanges();
        return item;
    }

    private void AddStep(Resource lesson, Resource? resource = null, Quiz? quiz = null)
    {
        _context.LessonItems.Add(new LessonItem
        {
            LessonId = lesson.Id,
            Order = _context.LessonItems.Count(i => i.LessonId == lesson.Id) + 1,
            ResourceId = resource?.Id,
            QuizId = quiz?.Id
        });
        _context.SaveChanges();
    }

    private bool Sees(Resource resource, ResourceViewer viewer) =>
        _context.Resources.VisibleTo(viewer).Any(r => r.Id == resource.Id);

    private bool Practises(Quiz quiz, ResourceViewer? viewer) =>
        _context.Quizzes.PractisableBy(viewer).Any(q => q.Id == quiz.Id);

    // ---------- Who sees a course's own resource ----------

    [Fact]
    public void PrivateCourse_VisibleItem_IsSeenByMembersAndTeachers_NotByOthers()
    {
        var course = AddCourse();
        var resource = AddResource(course.Id);
        AddItem(AddTopic(course), resource);

        Assert.True(Sees(resource, StudentViewer));
        Assert.True(Sees(resource, CoTeacherViewer));
        Assert.True(Sees(resource, OwnerViewer));
        Assert.True(Sees(resource, TestViewers.Administrator()));

        Assert.False(Sees(resource, PendingViewer));
        Assert.False(Sees(resource, StrangerViewer));
        Assert.False(Sees(resource, ResourceViewer.Anonymous));
    }

    [Fact]
    public void CatalogAudience_DoesNotOpenACourseResource()
    {
        // The audience says "everyone", but a course's own resource follows the course
        var course = AddCourse();
        var resource = AddResource(course.Id, owner: CoTeacher, audience: ResourceAudience.Everyone);
        AddItem(AddTopic(course), resource);

        Assert.False(Sees(resource, StrangerStudentViewer));
        Assert.False(ResourceVisibility.CanView(resource, StrangerStudentViewer));
        Assert.True(ResourceVisibility.CanView(resource, CoTeacherViewer));
    }

    [Fact]
    public void HiddenItem_HiddenTopic_OrNoItem_HideItFromStudents_NotFromTeachers()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var hiddenItem = AddResource(course.Id, owner: CoTeacher);
        AddItem(topic, hiddenItem, hidden: true);
        var inHiddenTopic = AddResource(course.Id, owner: CoTeacher);
        AddItem(AddTopic(course, hidden: true), inHiddenTopic);
        var notPlaced = AddResource(course.Id, owner: CoTeacher);

        foreach (var resource in new[] { hiddenItem, inHiddenTopic, notPlaced })
        {
            Assert.False(Sees(resource, StudentViewer));
            Assert.True(Sees(resource, OwnerViewer));
            Assert.True(Sees(resource, CoTeacherViewer));
        }
    }

    [Fact]
    public void ShownBothHiddenAndVisible_IsSeenThroughTheVisibleItem()
    {
        var course = AddCourse();
        var resource = AddResource(course.Id);
        AddItem(AddTopic(course), resource, hidden: true);
        AddItem(AddTopic(course), resource);

        Assert.True(Sees(resource, StudentViewer));
    }

    [Fact]
    public void PublicCourse_IsReadByGuestsAndVisitors_OpenCourse_OnlyByMembers()
    {
        var publicCourse = AddCourse(CourseAccess.Public);
        var shared = AddResource(publicCourse.Id);
        AddItem(AddTopic(publicCourse), shared);
        var openCourse = AddCourse(CourseAccess.Open);
        var open = AddResource(openCourse.Id);
        AddItem(AddTopic(openCourse), open);

        Assert.True(Sees(shared, ResourceViewer.Anonymous));
        Assert.True(Sees(shared, StrangerViewer));
        Assert.True(Sees(shared, PendingViewer));

        Assert.False(Sees(open, ResourceViewer.Anonymous));
        Assert.False(Sees(open, StrangerViewer));
        Assert.True(Sees(open, StudentViewer));
    }

    [Fact]
    public void CourseHiddenByAdministrator_IsSeenOnlyByItsTeachers()
    {
        var course = AddCourse(CourseAccess.Public, hiddenByAdmin: true);
        var resource = AddResource(course.Id, owner: CoTeacher);
        AddItem(AddTopic(course), resource);

        Assert.False(Sees(resource, StudentViewer));
        Assert.False(Sees(resource, ResourceViewer.Anonymous));
        Assert.True(Sees(resource, OwnerViewer));
    }

    [Fact]
    public void StepOfAVisibleLesson_IsSeenWithoutItsOwnItem()
    {
        var course = AddCourse();
        var lesson = AddResource(course.Id, ResourceKind.Lesson);
        var step = AddResource(course.Id, owner: CoTeacher);
        var quiz = AddQuiz(course.Id, owner: CoTeacher);
        AddStep(lesson, step);
        AddStep(lesson, quiz: quiz);
        var item = AddItem(AddTopic(course), lesson);

        Assert.True(Sees(step, StudentViewer));
        Assert.True(Practises(quiz, StudentViewer));

        item.IsHidden = true;
        _context.SaveChanges();
        Assert.False(Sees(step, StudentViewer));
        Assert.False(Practises(quiz, StudentViewer));
    }

    [Fact]
    public async Task Details_File_AndFavorites_FollowTheCourse()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var resource = AddResource(course.Id);
        _context.ResourceFiles.Add(new ResourceFile
        {
            ResourceId = resource.Id, StorageKey = "resources/x.pdf", FileName = "x.pdf", ContentType = "application/pdf",
            Sha256 = new string('a', 64), UploadedOn = DateTime.UtcNow
        });
        _context.SaveChanges();
        var item = AddItem(topic, resource);
        var resources = new ResourceService(_context);
        var favorites = new FavoriteService(_context);

        Assert.NotNull(await resources.GetDetailsAsync(resource.Id, StudentViewer));
        Assert.NotNull(await resources.GetFileAsync(resource.Id, StudentViewer));
        Assert.True((await favorites.AddAsync(StudentViewer, resource.Id)).Succeeded);
        Assert.Single((await favorites.GetFavoritesAsync(StudentViewer, 1)).Items);

        item.IsHidden = true;
        _context.SaveChanges();

        Assert.Null(await resources.GetDetailsAsync(resource.Id, StudentViewer));
        Assert.Null(await resources.GetFileAsync(resource.Id, StudentViewer));
        Assert.False(await resources.CanViewAsync(resource.Id, StudentViewer));
        Assert.Empty((await favorites.GetFavoritesAsync(StudentViewer, 1)).Items);
        Assert.NotNull(await resources.GetDetailsAsync(resource.Id, StrangerViewer with { IsAdministrator = true }));
    }

    // ---------- Never in the catalog ----------

    [Fact]
    public async Task Catalog_ListsNoCourseContent_EvenForItsOwner()
    {
        var course = AddCourse(CourseAccess.Public);
        var own = AddResource(course.Id);
        AddItem(AddTopic(course), own);
        var catalog = AddResource();
        var resources = new ResourceService(_context);

        foreach (var viewer in new[] { OwnerViewer, TestViewers.Administrator(), ResourceViewer.Anonymous })
        {
            var page = await resources.SearchAsync(new ResourceFilter { Viewer = viewer });
            Assert.Equal(catalog.Id, Assert.Single(page.Items).Id);
            Assert.Equal(1, (await resources.GetCatalogFacetsAsync(new ResourceFilter { Viewer = viewer })).Total);
        }
    }

    [Fact]
    public async Task PublishedPractices_ListNoCourseQuiz()
    {
        var course = AddCourse(CourseAccess.Public);
        AddItem(AddTopic(course), quiz: AddQuiz(course.Id));
        var catalog = AddQuiz();

        var page = await new QuizService(_context, new QuizItemService(_context)).GetPublishedPracticeAsync(1);

        Assert.Equal(catalog.Id, Assert.Single(page.Items).Quiz.Id);
    }

    // ---------- Practising a course's own quiz ----------

    [Fact]
    public async Task CoursePractice_IsOpenedOnlyByThoseWhoSeeIt()
    {
        var course = AddCourse();
        var quiz = AddQuiz(course.Id);
        var item = AddItem(AddTopic(course), quiz: quiz);
        var quizzes = new QuizService(_context, new QuizItemService(_context));
        var practice = new PracticeService(_context, new QuizItemService(_context));

        Assert.True((await quizzes.GetPracticeSetAsync(quiz.Id, viewer: StudentViewer)).Succeeded);
        Assert.Equal(ServiceError.NotFound, (await quizzes.GetPracticeSetAsync(quiz.Id)).Error);
        Assert.Equal(ServiceError.NotFound, (await quizzes.GetPracticeSetAsync(quiz.Id, viewer: StrangerViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await quizzes.GradePracticeAsync(quiz.Id, new List<int>(),
            new Dictionary<int, SubmittedAnswer>(), viewer: StrangerViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await new CodeCheckService(_context)
            .CheckPracticeAsync(quiz.Id, 1, "print(1)", viewer: StrangerViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await practice.GetOrStartAsync(quiz.Id, Stranger)).Error);

        item.IsHidden = true;
        _context.SaveChanges();
        Assert.False(Practises(quiz, StudentViewer));
        Assert.True(Practises(quiz, CoTeacherViewer));
    }

    [Fact]
    public void PublicCoursePractice_IsOpenToGuests_UnpublishedToNobodyButTeachers()
    {
        var course = AddCourse(CourseAccess.Public);
        var topic = AddTopic(course);
        var quiz = AddQuiz(course.Id);
        var draft = AddQuiz(course.Id, published: false);
        AddItem(topic, quiz: quiz);
        AddItem(topic, quiz: draft);

        Assert.True(Practises(quiz, null));
        Assert.True(Practises(quiz, StrangerViewer));
        Assert.False(Practises(draft, StudentViewer));
        Assert.True(Practises(AddQuiz(), null));
    }

    // ---------- Lessons ----------

    [Fact]
    public async Task LessonPath_ShowsTheCourseStepsToStudents()
    {
        var course = AddCourse();
        var lesson = AddResource(course.Id, ResourceKind.Lesson);
        var step = AddResource(course.Id, owner: CoTeacher, audience: ResourceAudience.Teachers);
        var quiz = AddQuiz(course.Id, owner: CoTeacher);
        AddStep(lesson, step);
        AddStep(lesson, quiz: quiz);
        AddItem(AddTopic(course), lesson);

        var path = await new LessonService(_context).GetPathAsync(lesson.Id, StudentViewer);

        Assert.NotNull(path);
        Assert.Equal(2, path!.Steps.Count);
        Assert.All(path.Steps, s => Assert.True(s.IsAvailable));
        Assert.False(path.Steps[0].HiddenFromStudents);
    }

    [Fact]
    public async Task LessonSteps_OfferCourseContentOnlyInALessonOfThatCourse()
    {
        var course = AddCourse();
        var courseLesson = AddResource(course.Id, ResourceKind.Lesson);
        var catalogLesson = AddResource(kind: ResourceKind.Lesson);
        var own = AddResource(course.Id);
        var other = AddResource(AddCourse().Id);
        var ownQuiz = AddQuiz(course.Id, owner: CoTeacher);
        var lessons = new LessonService(_context);

        var inCourse = await lessons.GetCandidatesAsync(courseLesson.Id, OwnerViewer, LessonCandidateSource.Free, null, false, 1);
        Assert.Contains(inCourse.Value!.Items, c => c.Id == own.Id);
        Assert.DoesNotContain(inCourse.Value.Items, c => c.Id == other.Id);
        var quizzes = await lessons.GetCandidatesAsync(courseLesson.Id, OwnerViewer, LessonCandidateSource.Quizzes, null, false, 1);
        Assert.Contains(quizzes.Value!.Items, c => c.Id == ownQuiz.Id);

        var inCatalog = await lessons.GetCandidatesAsync(catalogLesson.Id, OwnerViewer, LessonCandidateSource.Free, null, false, 1);
        Assert.DoesNotContain(inCatalog.Value!.Items, c => c.Id == own.Id);

        Assert.Equal(ServiceError.NotFound, (await lessons.AddAsync(catalogLesson.Id, OwnerViewer,
            new[] { new LessonTarget(LessonStepKind.Resource, own.Id) })).Error);
        Assert.Equal(ServiceError.NotFound, (await lessons.AddAsync(courseLesson.Id, OwnerViewer,
            new[] { new LessonTarget(LessonStepKind.Resource, other.Id) })).Error);
        Assert.True((await lessons.AddAsync(courseLesson.Id, OwnerViewer,
            new[] { new LessonTarget(LessonStepKind.Resource, own.Id), new LessonTarget(LessonStepKind.Quiz, ownQuiz.Id) })).Succeeded);
    }

    // ---------- Making content in a course ----------

    private ResourceInput LinkInput(int? topicId) => new()
    {
        Title = "Дроби",
        Author = "Автор",
        Url = "https://example.com/fractions-" + Guid.NewGuid(),
        Kind = ResourceKind.Lesson,
        Audience = ResourceAudience.Teachers,
        LicenseId = _license.Id,
        CategoryIds = new() { _math.Id },
        GradeLevelIds = new() { _fifth.Id },
        CourseTopicId = topicId
    };

    [Fact]
    public async Task Create_InATopic_MakesItTheCoursesOwnItemAtTheEnd()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        AddItem(topic, AddResource());

        var result = await new ResourceService(_context).CreateAsync(LinkInput(topic.Id), CoTeacher);

        Assert.True(result.Succeeded);
        var resource = await _context.Resources.AsNoTracking().SingleAsync(r => r.Id == result.Value!.Id);
        Assert.Equal(course.Id, resource.CourseId);
        Assert.Equal(ResourceAudience.Everyone, resource.Audience);
        var item = await _context.CourseItems.AsNoTracking().SingleAsync(i => i.ResourceId == resource.Id);
        Assert.Equal(topic.Id, item.TopicId);
        Assert.Equal(2, item.Order);
        Assert.False(item.IsHidden);
    }

    [Fact]
    public async Task Create_InATopic_IsRefusedToThoseWhoMayNotEditTheCourse()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var archivedTopic = AddTopic(AddCourse(archived: true));
        var resources = new ResourceService(_context);

        Assert.Equal(ServiceError.Forbidden, (await resources.CreateAsync(LinkInput(topic.Id), Student)).Error);
        Assert.Equal(ServiceError.NotFound, (await resources.CreateAsync(LinkInput(topic.Id), Stranger)).Error);
        Assert.Equal(ServiceError.NotFound, (await resources.CreateAsync(LinkInput(9999), Owner)).Error);
        Assert.Equal(ServiceError.Conflict, (await resources.CreateAsync(LinkInput(archivedTopic.Id), Owner)).Error);
        Assert.Empty(_context.Resources);
    }

    [Fact]
    public async Task Create_InAFullTopic_IsRefused()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        for (var i = 0; i < CourseItem.MaxPerTopic; i++)
        {
            AddItem(topic, AddResource());
        }

        var result = await new ResourceService(_context).CreateAsync(LinkInput(topic.Id), Owner);

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task CreateDocument_InATopic_IsTheCoursesOwn()
    {
        var topic = AddTopic(AddCourse());
        var input = new ResourceInput
        {
            Title = "Бележки", Author = "Автор", LicenseId = _license.Id, CourseTopicId = topic.Id,
            CategoryIds = new() { _math.Id }, GradeLevelIds = new() { _fifth.Id }
        };

        var result = await new ResourceUploadService(_context, _storage).CreateDocumentAsync(input, "# Бележки", Owner);

        Assert.True(result.Succeeded);
        Assert.Equal(topic.CourseId, (await _context.Resources.AsNoTracking().SingleAsync()).CourseId);
        Assert.Single(_context.CourseItems.Where(i => i.TopicId == topic.Id));
    }

    [Fact]
    public async Task CreateDocument_RefusedPlacement_StoresNoFile()
    {
        var topic = AddTopic(AddCourse());
        var input = new ResourceInput
        {
            Title = "Бележки", Author = "Автор", LicenseId = _license.Id, CourseTopicId = topic.Id,
            CategoryIds = new() { _math.Id }, GradeLevelIds = new() { _fifth.Id }
        };

        var result = await new ResourceUploadService(_context, _storage).CreateDocumentAsync(input, "# Бележки", Student);

        Assert.Equal(ServiceError.Forbidden, result.Error);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task CreateQuiz_InATopic_IsTheCoursesOwnPractice()
    {
        var topic = AddTopic(AddCourse());
        var quizzes = new QuizService(_context, new QuizItemService(_context));

        var practice = await quizzes.CreateAsync(new QuizInput("Дроби", null, QuizMode.Practice, null) { CourseTopicId = topic.Id }, CoTeacher);
        var exam = await quizzes.CreateAsync(new QuizInput("Изпит", null, QuizMode.Exam, 30) { CourseTopicId = topic.Id }, CoTeacher);
        var byStudent = await quizzes.CreateAsync(new QuizInput("Мое", null, QuizMode.Practice, null) { CourseTopicId = topic.Id }, Student);

        Assert.True(practice.Succeeded);
        Assert.Equal(topic.CourseId, practice.Value!.CourseId);
        Assert.Single(_context.CourseItems.Where(i => i.QuizId == practice.Value.Id));
        Assert.Equal(ServiceError.Invalid, exam.Error);
        Assert.Equal(ServiceError.Forbidden, byStudent.Error);
        Assert.Single(_context.Quizzes);
    }

    [Fact]
    public async Task Placement_DescribesTheTopic_ForThoseWhoMayEdit()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var service = new CourseService(_context);

        var placement = await service.GetPlacementAsync(topic.Id, CoTeacherViewer);

        Assert.Equal(new CourseTopicPlacement(course.Id, "Курс", topic.Id, "Тема", course.OwnerId), placement.Value);
        Assert.Equal(ServiceError.Forbidden, (await service.GetPlacementAsync(topic.Id, StudentViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await service.GetPlacementAsync(topic.Id, StrangerViewer)).Error);
    }

    [Fact]
    public async Task SetAudience_OfACourseResource_IsRefused()
    {
        var course = AddCourse();
        var resource = AddResource(course.Id);

        var result = await new ResourceService(_context).SetAudienceAsync(resource.Id, ResourceAudience.Teachers, Owner, false);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal(ResourceAudience.Everyone, _context.Resources.AsNoTracking().Single().Audience);
    }

    // ---------- Deleting the course ----------

    [Fact]
    public async Task Delete_RemovesTheOwnContentAndItsFiles_KeepsTheCatalog()
    {
        var course = AddCourse();
        var topic = AddTopic(course);
        var upload = AddResource(course.Id, ResourceKind.Upload, owner: CoTeacher);
        _context.ResourceFiles.Add(new ResourceFile
        {
            ResourceId = upload.Id, StorageKey = "resources/a.pdf", FileName = "a.pdf", ContentType = "application/pdf",
            Sha256 = new string('b', 64), UploadedOn = DateTime.UtcNow, CoverKey = "covers/a.jpg", CoverContentType = "image/jpeg"
        });
        var quiz = AddQuiz(course.Id, owner: CoTeacher);
        var question = new Question { QuizId = quiz.Id, Text = "Въпрос [[img:1]]", Type = QuestionType.SingleChoice };
        _context.Questions.Add(question);
        _context.SaveChanges();
        _context.QuestionImages.Add(new QuestionImage
        {
            QuestionId = question.Id, Number = 1, StorageKey = "questions/q.png", FileName = "q.png", ContentType = "image/png", SizeBytes = 3
        });
        _context.SaveChanges();
        foreach (var key in new[] { "resources/a.pdf", "covers/a.jpg", "questions/q.png" })
        {
            _storage.Files[key] = Encoding.UTF8.GetBytes("x");
        }

        var catalog = AddResource();
        var catalogQuiz = AddQuiz();
        AddItem(topic, upload);
        AddItem(topic, quiz: quiz);
        AddItem(topic, catalog);
        AddItem(topic, quiz: catalogQuiz);

        var service = new CourseService(_context, _storage);
        var own = await service.GetOwnContentAsync(course.Id, OwnerViewer);
        Assert.Equal(new CourseOwnContent(1, 1, false), own.Value);

        var result = await service.DeleteAsync(course.Id, OwnerViewer);

        Assert.True(result.Succeeded);
        Assert.Empty(_context.Courses);
        Assert.Equal(catalog.Id, Assert.Single(_context.Resources.AsNoTracking()).Id);
        Assert.Equal(catalogQuiz.Id, Assert.Single(_context.Quizzes.AsNoTracking()).Id);
        Assert.Empty(_context.CourseItems);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task Delete_WithExamAttemptsOnItsPractices_IsOnlyArchived()
    {
        var course = AddCourse();
        var quiz = AddQuiz(course.Id);
        _context.QuizAttempts.Add(new QuizAttempt { QuizId = quiz.Id, Token = Guid.NewGuid(), StudentName = "Ученик", StartedOn = DateTime.UtcNow });
        _context.SaveChanges();
        var service = new CourseService(_context, _storage);

        Assert.True((await service.GetOwnContentAsync(course.Id, OwnerViewer)).Value!.HasAttempts);
        Assert.Equal(ServiceError.Conflict, (await service.DeleteAsync(course.Id, OwnerViewer)).Error);
        Assert.Single(_context.Courses);
        Assert.Single(_context.Quizzes);
    }

    [Fact]
    public async Task GetOwnContent_IsOnlyForThoseWhoManageTheCourse()
    {
        var course = AddCourse();
        var service = new CourseService(_context);

        Assert.Equal(ServiceError.Forbidden, (await service.GetOwnContentAsync(course.Id, CoTeacherViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await service.GetOwnContentAsync(course.Id, StrangerViewer)).Error);
        Assert.True((await service.GetOwnContentAsync(course.Id, TestViewers.Administrator())).Succeeded);
    }

    // ---------- The same link and the same file in several places ----------

    private const string SharedLink = "https://example.com/shared";

    private ResourceInput SharedInput(int? topicId, string title = "Общ материал") => new()
    {
        Title = title, Author = "Автор", Url = SharedLink, Kind = ResourceKind.External, LicenseId = _license.Id,
        CourseTopicId = topicId, CategoryIds = new() { _math.Id }, GradeLevelIds = new() { _fifth.Id }
    };

    [Fact]
    public async Task TheSameLink_MayBeInTheCatalogAndInEveryCourse_ButOncePerPlace()
    {
        var resources = new ResourceService(_context);
        var first = AddTopic(AddCourse());
        var second = AddTopic(AddCourse());

        foreach (var topic in new int?[] { null, first.Id, second.Id })
        {
            var added = await resources.CreateAsync(SharedInput(topic), Owner);
            Assert.True(added.Succeeded, added.Message);

            var again = await resources.CreateAsync(SharedInput(topic), Owner);
            Assert.Equal(ServiceError.Conflict, again.Error);
            Assert.Contains(topic == null ? "в библиотеката" : "в курса", again.Message);
        }

        Assert.Equal(3, _context.Resources.Count());
    }

    [Fact]
    public async Task TheSameLink_InAnotherTopicOfTheCourse_IsRefused()
    {
        var resources = new ResourceService(_context);
        var course = AddCourse();
        await resources.CreateAsync(SharedInput(AddTopic(course).Id), Owner);

        Assert.Equal(ServiceError.Conflict, (await resources.CreateAsync(SharedInput(AddTopic(course).Id), CoTeacher)).Error);
    }

    [Fact]
    public async Task FindByUrl_NeverTellsAboutAnotherCourse()
    {
        var resources = new ResourceService(_context);
        var course = AddCourse();
        var other = AddCourse();
        var own = (await resources.CreateAsync(SharedInput(AddTopic(course).Id), Owner)).Value!;

        Assert.Null(await resources.FindByUrlAsync(SharedLink));
        Assert.Null(await resources.FindByUrlAsync(SharedLink, other.Id));
        Assert.Equal(own.Id, (await resources.FindByUrlAsync(SharedLink, course.Id))!.Id);
    }

    [Fact]
    public async Task Update_ChecksTheLinkInThePlaceOfTheResource()
    {
        var resources = new ResourceService(_context);
        var topic = AddTopic(AddCourse());
        await resources.CreateAsync(SharedInput(null), Owner);
        var inCourse = AddResource(topic.CourseId);
        var inCatalog = AddResource();

        // The link is taken in the catalog only
        Assert.Equal(ServiceError.Conflict, (await resources.UpdateAsync(inCatalog.Id, SharedInput(null), Owner, false)).Error);
        Assert.True((await resources.UpdateAsync(inCourse.Id, SharedInput(null), Owner, false)).Succeeded);

        // Now also in the course
        var another = AddResource(topic.CourseId);
        var refused = await resources.UpdateAsync(another.Id, SharedInput(null), Owner, false);
        Assert.Equal(ServiceError.Conflict, refused.Error);
        Assert.Contains("в курса", refused.Message);
    }

    [Fact]
    public async Task TheSameFile_MayBeInTheCatalogAndInEveryCourse_ButOncePerPlace()
    {
        var uploads = new ResourceUploadService(_context, _storage);
        var first = AddTopic(AddCourse());
        var second = AddTopic(AddCourse());

        foreach (var topic in new int?[] { null, first.Id, second.Id })
        {
            Assert.True((await uploads.CreateDocumentAsync(SharedInput(topic), "# Бележки", Owner)).Succeeded);

            var again = await uploads.CreateDocumentAsync(SharedInput(topic), "# Бележки", Owner);
            Assert.Equal(ServiceError.Conflict, again.Error);
            Assert.Contains(topic == null ? "в библиотеката" : "в курса", again.Message);
        }

        // Every copy has a file of its own: deleting one does not empty the others
        Assert.Equal(3, _storage.Files.Count);
        Assert.Equal(3, _context.ResourceFiles.Select(f => f.StorageKey).Distinct().Count());
    }

    [Fact]
    public async Task ANewVersionOfAFile_IsComparedOnlyInThePlaceOfTheResource()
    {
        var uploads = new ResourceUploadService(_context, _storage);
        var topic = AddTopic(AddCourse());
        await uploads.CreateDocumentAsync(SharedInput(null), "# Общ текст", Owner);
        var inCourse = (await uploads.CreateDocumentAsync(SharedInput(topic.Id), "# Първи", Owner)).Value!;
        var another = (await uploads.CreateDocumentAsync(SharedInput(topic.Id), "# Втори", Owner)).Value!;

        Assert.True((await uploads.UpdateDocumentAsync(inCourse.Id, "# Общ текст", Owner, false)).Succeeded);

        var refused = await uploads.UpdateDocumentAsync(another.Id, "# Общ текст", Owner, false);
        Assert.Equal(ServiceError.Conflict, refused.Error);
        Assert.Contains("в курса", refused.Message);
    }

    [Fact]
    public async Task Import_DoesNotTellAboutACoursesMaterial()
    {
        var resources = new ResourceService(_context);
        await resources.CreateAsync(SharedInput(AddTopic(AddCourse()).Id, "Таен урок"), Owner);
        var import = new ResourceImportService(_context, resources);
        var csv = $"title;author;url;license;subjects;grades\nОбщ материал;Автор;{SharedLink};{_license.Name};{_math.Name};5";

        var preview = await import.PreviewAsync(csv);

        Assert.Equal(ResourceImportRowStatus.New, Assert.Single(preview.Rows).Status);
        Assert.Equal(1, (await import.ImportAsync(csv)).ImportedCount);
    }
}
