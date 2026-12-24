using Microsoft.EntityFrameworkCore;
using Moq;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>What is given to a group of a public course is shown only to the group's students, on every way to it.</summary>
public class CourseGroupTests
{
    private const string Owner = "owner";
    private const string InA = "in-a";
    private const string InB = "in-b";
    private const string NoGroup = "no-group";
    private const string Pending = "pending-in-a";
    private const string Visitor = "visitor";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseGroup _a = new() { Name = "А" };
    private readonly CourseGroup _b = new() { Name = "Б" };
    private readonly CourseTopic _topic = new() { Title = "Тема", Order = 2 };
    private readonly Course _course;
    private readonly Resource _lesson;
    private readonly Resource _step;
    private readonly Quiz _practice;
    private readonly ExamAssignment _exam;
    private readonly Assignment _assignment;

    public CourseGroupTests()
    {
        _course = new Course
        {
            Title = "Курс", Access = CourseAccess.Public, License = new License { Name = "CC BY 4.0", AllowsCopying = true },
            OwnerId = Owner, CreatedOn = DateTime.UtcNow, Groups = { _a, _b }
        };
        CourseMember Student(string id, CourseGroup? group, CourseMemberStatus status = CourseMemberStatus.Active) =>
            new() { UserId = id, Role = CourseRole.Student, Status = status, Group = group, JoinedOn = DateTime.UtcNow };
        _course.Members.Add(Student(InA, _a));
        _course.Members.Add(Student(InB, _b));
        _course.Members.Add(Student(NoGroup, null));
        _course.Members.Add(Student(Pending, _a, CourseMemberStatus.Pending));
        _course.Topics.Add(new CourseTopic { Title = CourseTopic.AnnouncementsTitle, Order = 1, IsAnnouncements = true });
        _course.Topics.Add(_topic);

        Resource Material(string title, ResourceKind kind) => new()
        {
            Title = title, Author = "x", Url = "https://example.com/" + title, Kind = kind, Course = _course, OwnerId = Owner,
            Audience = ResourceAudience.Everyone
        };
        (_lesson, _step) = (Material("lesson", ResourceKind.Lesson), Material("step", ResourceKind.External));
        _lesson.Steps.Add(new LessonItem { Order = 1, Resource = _step });
        _practice = new Quiz { Title = "Упражнение", IsPublished = true, OwnerId = Owner, Course = _course, CreatedOn = DateTime.UtcNow };
        _exam = new ExamAssignment { Quiz = _practice, Course = _course, Code = "ABC234", IsOpen = true, CreatedOn = DateTime.UtcNow };
        _assignment = new Assignment { Title = "Задание", Course = _course, IsOpen = true, CreatedOn = DateTime.UtcNow };
        _topic.Items.Add(new CourseItem { Order = 1, Resource = _lesson });
        _topic.Items.Add(new CourseItem { Order = 2, Quiz = _practice });
        _topic.Items.Add(new CourseItem { Order = 3, ExamAssignment = _exam });
        _topic.Items.Add(new CourseItem { Order = 4, Assignment = _assignment });
        _context.AddRange(_course, _lesson, _step, _practice, _exam, _assignment);
        _context.SaveChanges();
    }

    private void GiveTo(IEnumerable<CourseGroup> topic, IEnumerable<CourseGroup> items)
    {
        _topic.Groups = topic.ToList();
        foreach (var item in _topic.Items)
        {
            item.Groups = items.ToList();
        }

        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    private static ResourceViewer Viewer(string? id) => id == null ? ResourceViewer.Anonymous : TestViewers.Student(id);

    // The course page, the lesson, its step, the practice, the assignment and the exam: opened or not
    private async Task<string> OpensAsync(string? id)
    {
        var viewer = Viewer(id);
        var page = await new CourseService(_context).GetAsync(_course.Id, viewer);
        var inTopic = page!.Topics.Where(t => !t.IsAnnouncements).Sum(t => t.Items.Count);
        var resources = await _context.Resources.VisibleTo(viewer).Select(r => r.Id).ToListAsync();
        var works = new[]
        {
            resources.Contains(_lesson.Id),
            resources.Contains(_step.Id),
            await _context.Quizzes.PractisableBy(viewer).AnyAsync(q => q.Id == _practice.Id),
            (await new SubmissionService(_context, new InMemoryFileStorage()).GetAsync(_assignment.Id, viewer)).Succeeded,
            id != null && (await new CourseExamService(_context, Mock.Of<IQuizItemService>()).GetEntryAsync(_exam.Id, id)).Succeeded
        };
        return inTopic + ":" + string.Concat(works.Select(w => w ? '1' : '0'));
    }

    private const string All = "4:11111";
    private const string Public = "2:11100";
    private const string Nothing = "0:00000";

    [Theory]
    [InlineData("", "", All, All, All, Public)]
    [InlineData("А", "", All, Nothing, Nothing, Nothing)]
    [InlineData("", "Б", Nothing, All, Nothing, Nothing)]
    [InlineData("А", "А", All, Nothing, Nothing, Nothing)]
    [InlineData("А", "Б", Nothing, Nothing, Nothing, Nothing)]
    [InlineData("АБ", "Б", Nothing, All, Nothing, Nothing)]
    [InlineData("АБ", "", All, All, Nothing, Nothing)]
    public async Task ContentForAGroup_OpensOnlyForItsStudents(
        string topic, string items, string inA, string inB, string noGroup, string everybody)
    {
        IEnumerable<CourseGroup> Named(string names) => new[] { _a, _b }.Where(g => names.Contains(g.Name)).ToList();
        GiveTo(Named(topic), Named(items));

        Assert.Equal(inA, await OpensAsync(InA));
        Assert.Equal(inB, await OpensAsync(InB));
        Assert.Equal(noGroup, await OpensAsync(NoGroup));
        // A request with a group chosen in advance does not open the group's content before it is approved
        Assert.Equal(everybody, await OpensAsync(Pending));
        Assert.Equal(everybody, await OpensAsync(Visitor));
        Assert.Equal(everybody, await OpensAsync(null));
        Assert.Equal(4, (await new CourseService(_context).GetAsync(_course.Id, TestViewers.Teacher(Owner)))!.Topics.Last().Items.Count);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("А", "")]
    [InlineData("", "Б")]
    [InlineData("АБ", "Б")]
    public async Task TheRuleInMemory_IsTheOneInSql(string topicGroups, string itemGroups)
    {
        IEnumerable<CourseGroup> Named(string names) => new[] { _a, _b }.Where(g => names.Contains(g.Name)).ToList();
        GiveTo(Named(topicGroups), Named(itemGroups));
        // Loaded without asking for the groups: they always come along
        var topic = await _context.CourseTopics.AsNoTracking().Include(t => t.Items).SingleAsync(t => t.Id == _topic.Id);

        foreach (var (user, group) in new (string?, int?)[]
                 {
                     (InA, _a.Id), (InB, _b.Id), (NoGroup, null), (Pending, null), (Visitor, null), (Owner, null), (null, null)
                 })
        {
            Assert.Equal(await _context.CourseTopics.Where(CourseVisibility.ShownTopic(user)).AnyAsync(t => t.Id == topic.Id),
                CourseVisibility.IsShown(topic, group));
            Assert.Equal(await _context.CourseItems.Where(CourseVisibility.ShownItem(user)).AnyAsync(i => i.TopicId == topic.Id),
                CourseVisibility.IsShown(topic.Items.First(), group));
        }

        Assert.True(CourseVisibility.IsPublished(topic) && CourseVisibility.IsPublished(topic.Items.First()));
    }

    [Fact]
    public async Task HiddenWins_OverTheGroup()
    {
        _topic.IsHidden = true;
        GiveTo(new[] { _a }, Array.Empty<CourseGroup>());

        Assert.Equal(Nothing, await OpensAsync(InA));
    }

    [Fact]
    public async Task ThePreviewAsAStudent_ShowsWhatIsForEverybody()
    {
        GiveTo(Array.Empty<CourseGroup>(), new[] { _a });

        var preview = await new CourseService(_context).GetAsync(_course.Id, TestViewers.Teacher(Owner), new CoursePreview());

        Assert.Empty(preview!.Topics.Last().Items);
    }

    [Theory]
    [InlineData("А", 4)]
    [InlineData("Б", 0)]
    [InlineData(null, 0)]
    public async Task ThePreviewOfAGroup_ShowsWhatItsStudentsSee(string? group, int items)
    {
        GiveTo(new[] { _a }, Array.Empty<CourseGroup>());
        var id = group == null ? 999 : group == "А" ? _a.Id : _b.Id;

        var preview = await new CourseService(_context).GetAsync(_course.Id, TestViewers.Teacher(Owner), new CoursePreview(id));

        Assert.Equal(items, preview!.Topics.Where(t => !t.IsAnnouncements).Sum(t => t.Items.Count));
        Assert.Equal(group, preview.PreviewGroup?.Name);
        Assert.Equal(new[] { "А", "Б" }, preview.Groups.Select(g => g.Name));
        // Asking for a preview gives a student nothing, not even the names of the groups
        var student = await new CourseService(_context).GetAsync(_course.Id, Viewer(InB), new CoursePreview(_a.Id));
        Assert.False(student!.IsPreview);
        Assert.Empty(student.Groups);
        Assert.DoesNotContain(student.Topics, t => !t.IsAnnouncements);
    }

    [Theory]
    [InlineData("", "", null)]
    [InlineData("А", "", "А")]
    [InlineData("", "Б", "Б")]
    [InlineData("АБ", "Б", "Б")]
    [InlineData("А", "Б", "")]
    public async Task TheTeachersSeeWhoItIsFor_AndThatNobodySeesIt(string topicGroups, string itemGroups, string? expected)
    {
        IEnumerable<CourseGroup> Named(string names) => new[] { _a, _b }.Where(g => names.Contains(g.Name)).ToList();
        GiveTo(Named(topicGroups), Named(itemGroups));

        var topic = (await new CourseService(_context).GetAsync(_course.Id, TestViewers.Teacher(Owner)))!.Topics.Last();
        var item = await _context.CourseItems.Include(i => i.Topic).FirstAsync(i => i.TopicId == _topic.Id);

        Assert.Equal(topicGroups, string.Concat(topic.Groups.Select(g => g.Name)));
        Assert.All(topic.Items, i => Assert.Equal(itemGroups, string.Concat(i.Groups.Select(g => g.Name))));
        Assert.All(topic.Items, i => Assert.Equal(expected == "", i.IsForNobody));
        Assert.Equal(expected, CourseVisibility.GroupsOf(item) is { } groups ? string.Concat(groups.Select(g => g.Name)) : null);
        foreach (var id in new int?[] { _a.Id, _b.Id, null })
        {
            Assert.Equal(CourseVisibility.IsShown(item, id), CourseVisibility.Includes(CourseVisibility.GroupsOf(item), id));
        }
    }

    [Fact]
    public void SomethingInSeveralPlaces_IsForThoseWhoSeeItNow()
    {
        CourseItem Place(CourseGroup? group, bool hidden = false) => new()
        {
            Topic = new CourseTopic(), IsHidden = hidden, Groups = group == null ? new List<CourseGroup>() : new List<CourseGroup> { group }
        };
        string? Groups(params CourseItem[] places) =>
            CourseVisibility.GroupsOf(places) is { } groups ? string.Concat(groups.Select(g => g.Name)) : null;

        Assert.Equal("АБ", Groups(Place(_b), Place(_a), Place(_a)));
        Assert.Null(Groups(Place(_a), Place(null)));
        Assert.Equal("А", Groups(Place(_a), Place(null, hidden: true)));
        Assert.Equal("Б", Groups(Place(_b, hidden: true)));
        Assert.Null(Groups());
    }

    [Fact]
    public async Task TheListOfAnAssignment_IsItsGroup_AndWhoeverHandedInWork()
    {
        GiveTo(Array.Empty<CourseGroup>(), new[] { _a });
        _context.Users.AddRange(new[] { InA, InB, NoGroup }.Select(id => new ApplicationUser { Id = id, UserName = id, FirstName = id, LastName = "Т" }));
        _context.AssignmentSubmissions.Add(new AssignmentSubmission
        {
            AssignmentId = _assignment.Id, UserId = InB, Number = 1, Status = SubmissionStatus.Submitted, SavedOn = DateTime.UtcNow, SubmittedOn = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        var rows = (await new ReviewService(_context).GetStudentsAsync(_assignment.Id, TestViewers.Teacher(Owner))).Value!;

        Assert.Equal(new[] { InA, InB }, rows.Select(r => r.UserId).Order());
    }

    [Fact]
    public async Task ThePreviewOfACopy_CountsTheGroups_OnlyForOnesOwnCourse()
    {
        var copies = new CourseCopyService(_context, new InMemoryFileStorage());

        Assert.Equal(2, (await copies.PreviewAsync(_course.Id, TestViewers.Teacher(Owner))).Value!.Groups);
        Assert.Equal(0, (await copies.PreviewAsync(_course.Id, TestViewers.Teacher("other"))).Value!.Groups);
    }

    [Fact]
    public async Task TheCourseList_CountsTheTopicsTheViewerOpens_AndAllOfThemForTheTeachers()
    {
        GiveTo(new[] { _a }, Array.Empty<CourseGroup>());
        async Task<int> CountAsync(ResourceViewer viewer) => (await new CourseCatalogService(_context)
            .SearchAsync(new CourseFilter { Scope = viewer.UserId == null ? CourseScope.Shared : CourseScope.Mine }, viewer)).Items.Single().TopicCount;

        Assert.Equal(1, await CountAsync(Viewer(InA)));
        Assert.Equal(0, await CountAsync(Viewer(InB)));
        Assert.Equal(0, await CountAsync(Viewer(null)));
        Assert.Equal(1, await CountAsync(TestViewers.Teacher(Owner)));
    }

    [Fact]
    public async Task ACopyOfOnesOwnCourse_KeepsTheGroupsWithoutTheirStudents()
    {
        GiveTo(new[] { _a }, new[] { _a, _b });

        var copied = (await new CourseCopyService(_context, new InMemoryFileStorage()).CopyAsync(_course.Id, TestViewers.Teacher(Owner))).Value!;

        _context.ChangeTracker.Clear();
        var copy = await _context.Courses.Include(c => c.Groups).ThenInclude(g => g.Members)
            .Include(c => c.Topics).ThenInclude(t => t.Items).SingleAsync(c => c.Id == copied.CourseId);
        Assert.Equal(new[] { "А", "Б" }, copy.Groups.Select(g => g.Name).Order());
        Assert.All(copy.Groups, g => Assert.Empty(g.Members));
        var topic = copy.Topics.Single(t => !t.IsAnnouncements);
        Assert.Equal(copy.Groups.Single(g => g.Name == "А"), Assert.Single(topic.Groups));
        Assert.All(topic.Items, i => Assert.Equal(2, i.Groups.Count(copy.Groups.Contains)));
        Assert.Equal(4, await _context.CourseGroups.CountAsync());
    }

    [Fact]
    public async Task AnotherTeachersCopy_HasNothingThatIsForAGroup()
    {
        GiveTo(Array.Empty<CourseGroup>(), Array.Empty<CourseGroup>());
        var practice = await _context.CourseItems.SingleAsync(i => i.QuizId == _practice.Id);
        practice.Groups.Add(await _context.CourseGroups.FirstAsync());
        _context.CourseTopics.Add(new CourseTopic { CourseId = _course.Id, Order = 3, Title = "За група", Groups = { await _context.CourseGroups.FirstAsync() } });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var copied = (await new CourseCopyService(_context, new InMemoryFileStorage()).CopyAsync(_course.Id, TestViewers.Teacher("other"))).Value!;

        _context.ChangeTracker.Clear();
        var copy = await _context.Courses.Include(c => c.Groups).Include(c => c.Topics).ThenInclude(t => t.Items)
            .SingleAsync(c => c.Id == copied.CourseId);
        Assert.Empty(copy.Groups);
        Assert.NotNull(Assert.Single(copy.Topics.Single(t => !t.IsAnnouncements).Items).ResourceId);
    }

    [Fact]
    public async Task DeletingTheCourse_DeletesItsGroups()
    {
        GiveTo(new[] { _a }, new[] { _b });

        var result = await new CourseService(_context).DeleteAsync(_course.Id, TestViewers.Teacher(Owner));

        Assert.True(result.Succeeded, result.Message);
        Assert.Empty(_context.CourseGroups);
    }
}
