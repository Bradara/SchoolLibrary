using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>What a student has been through in a course: the marks, the percent, and where to go on.</summary>
public class CourseCompletionServiceTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseService _courses;
    private readonly CourseCompletionService _service;
    private readonly Course _course = new() { Title = "Курс", OwnerId = "owner", CreatedOn = DateTime.UtcNow, Access = CourseAccess.Public };
    private readonly CourseTopic _news = new() { Title = "Обявления", Order = 1, IsAnnouncements = true };
    private readonly CourseTopic _first = new() { Title = "Първа", Order = 2 };
    private readonly CourseTopic _second = new() { Title = "Втора", Order = 3 };
    private int _order;

    public CourseCompletionServiceTests()
    {
        _courses = new CourseService(_context);
        _service = new CourseCompletionService(_context, _courses);
        foreach (var topic in new[] { _news, _first, _second })
        {
            _course.Topics.Add(topic);
        }

        _context.Courses.Add(_course);
        foreach (var (id, role, status) in new[]
                 {
                     ("co", CourseRole.Teacher, CourseMemberStatus.Active), ("a", CourseRole.Student, CourseMemberStatus.Active),
                     ("b", CourseRole.Student, CourseMemberStatus.Active), ("p", CourseRole.Student, CourseMemberStatus.Pending)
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

    private CourseItem Place(CourseTopic topic, Action<CourseItem> target)
    {
        var item = new CourseItem { TopicId = topic.Id, Order = ++_order };
        target(item);
        return Save(item);
    }

    private CourseItem Material(CourseTopic? topic = null, bool hidden = false)
    {
        var resource = Save(new Resource
        {
            Title = $"Материал {_order}", Url = "https://example.org/" + _order, Kind = ResourceKind.External, CourseId = _course.Id,
            OwnerId = "owner", CreatedOn = DateTime.UtcNow
        });
        return Place(topic ?? _first, i => (i.ResourceId, i.IsHidden) = (resource.Id, hidden));
    }

    private CourseItem Practice() => Place(_first, i => i.QuizId = Save(new Quiz
    {
        Title = "Упражнение", CourseId = _course.Id, IsPublished = true, Mode = QuizMode.Practice, CreatedOn = DateTime.UtcNow
    }).Id);

    private CourseItem Exam(bool open = true, bool ofAClass = false) => Place(_first, i => i.ExamAssignmentId = Save(new ExamAssignment
    {
        Quiz = new Quiz { Title = "Изпит", CreatedOn = DateTime.UtcNow }, CourseId = ofAClass ? null : _course.Id,
        SchoolClass = ofAClass ? new SchoolClass { Name = "5а", OwnerId = "owner" } : null,
        Code = Guid.NewGuid().ToString("N")[..6], IsOpen = open, CreatedOn = DateTime.UtcNow
    }).Id);

    private CourseItem Homework(double? dueInHours = null, bool open = true, bool allowLate = true) => Place(_first, i => i.AssignmentId = Save(new Assignment
    {
        CourseId = _course.Id, Title = "Домашно", MaxPoints = 10, IsOpen = open, AllowLate = allowLate, CreatedOn = DateTime.UtcNow,
        DueOn = dueInHours == null ? null : DateTime.UtcNow.AddHours(dueInHours.Value)
    }).Id);

    private void Attempt(CourseItem exam, bool submitted, string userId = "a") => Save(new QuizAttempt
    {
        QuizId = _context.ExamAssignments.Single(e => e.Id == exam.ExamAssignmentId).QuizId, ExamAssignmentId = exam.ExamAssignmentId,
        UserId = userId, StudentName = "x", Token = Guid.NewGuid(), StartedOn = DateTime.UtcNow, SubmittedOn = submitted ? DateTime.UtcNow : null
    });

    private void Work(CourseItem homework, SubmissionStatus status, int number = 1) => Save(new AssignmentSubmission
    {
        AssignmentId = homework.AssignmentId!.Value, UserId = "a", Number = number, Status = status, SavedOn = DateTime.UtcNow
    });

    private async Task<CourseView> ViewAsync(string userId = "a") => (await _courses.GetAsync(_course.Id, TestViewers.Student(userId)))!;

    private async Task<CourseCompletion> GetAsync(string userId = "a") => (await _service.GetAsync(await ViewAsync(userId), userId))!;

    private async Task<CourseCompletion> OpenAsync(CourseItem item, string userId = "a") =>
        (await _service.OpenedAsync(await ViewAsync(userId), item.Id, userId))!;

    private static int? NextOf(CourseCompletion completion) => completion.Next?.Item.Id;

    [Fact]
    public async Task OnlyAnActiveStudentHasIt_AndNothingIsStoredForTheOthers()
    {
        var item = Material();
        foreach (var viewer in new[]
                 {
                     TestViewers.Teacher("owner"), TestViewers.Teacher("co"), TestViewers.Administrator(), TestViewers.Student("p"),
                     TestViewers.Student("visitor"), ResourceViewer.Anonymous
                 })
        {
            var course = (await _courses.GetAsync(_course.Id, viewer))!;
            Assert.Null(await _service.GetAsync(course, viewer.UserId));
            Assert.Null(await _service.OpenedAsync(course, item.Id, viewer.UserId));
            Assert.Equal(ServiceError.Forbidden, (await _service.SetDoneAsync(_course.Id, item.Id, true, viewer)).Error);
        }

        var preview = (await _courses.GetAsync(_course.Id, TestViewers.Teacher("owner"), new CoursePreview()))!;
        Assert.Null(await _service.OpenedAsync(preview, item.Id, "owner"));
        Assert.Empty(_context.CourseItemVisits);
    }

    [Fact]
    public async Task OpeningAMaterial_MarksIt_ForThatStudentOnly()
    {
        var (one, two) = (Material(), Material(_second));

        var before = await GetAsync();
        var after = await OpenAsync(one);

        Assert.Equal((0, 2, 0, false, (int?)one.Id), (before.Done, before.Total, before.Percent, before.IsStarted, NextOf(before)));
        Assert.Equal((1, 2, 50, true, (int?)two.Id), (after.Done, after.Total, after.Percent, after.IsStarted, NextOf(after)));
        var topics = (await ViewAsync()).Topics;
        Assert.Equal([(0, 0), (1, 1), (0, 1)], topics.Select(after.Of));
        Assert.Equal([false, true, false], topics.Select(after.IsDone));
        Assert.Equal(0, (await GetAsync("b")).Done);
    }

    [Fact]
    public async Task AMarkTakenOff_StaysOffWhenThePageOpensAgain()
    {
        var (one, two) = (Material(), Material());
        await OpenAsync(one);

        Assert.True((await _service.SetDoneAsync(_course.Id, one.Id, false, TestViewers.Student("a"))).Succeeded);
        var opened = await OpenAsync(one);
        Assert.Equal((0, (int?)one.Id), (opened.Done, NextOf(opened)));

        Assert.True((await _service.SetDoneAsync(_course.Id, one.Id, true, TestViewers.Student("a"))).Succeeded);
        Assert.Equal((1, (int?)two.Id), ((await GetAsync()).Done, NextOf(await GetAsync())));
        Assert.Single(_context.CourseItemVisits);
    }

    [Fact]
    public async Task SetDone_WorksWithoutAVisit_AndRefusesWhatIsNotAVisibleMaterial()
    {
        var (item, hidden, practice) = (Material(), Material(hidden: true), Practice());

        Assert.True((await _service.SetDoneAsync(_course.Id, item.Id, true, TestViewers.Student("a"))).Succeeded);

        foreach (var id in new[] { hidden.Id, practice.Id, 999 })
        {
            Assert.Equal(ServiceError.NotFound, (await _service.SetDoneAsync(_course.Id, id, true, TestViewers.Student("a"))).Error);
        }

        Assert.Equal(ServiceError.NotFound, (await _service.SetDoneAsync(999, item.Id, true, TestViewers.Student("a"))).Error);
        Assert.Equal(item.Id, Assert.Single(_context.CourseItemVisits).ItemId);
    }

    [Fact]
    public async Task AnItemTheStudentDoesNotSee_IsNotStored()
    {
        var hidden = Material(hidden: true);

        var completion = await OpenAsync(hidden);

        Assert.Equal((0, 0, null), (completion.Total, completion.Percent, NextOf(completion)));
        Assert.Empty(_context.CourseItemVisits);
    }

    [Fact]
    public async Task APractice_IsDoneOnceHandedIn_NotByOpeningIt()
    {
        var practice = Practice();
        Assert.Equal(0, (await OpenAsync(practice)).Done);

        var session = Save(new PracticeSession { QuizId = practice.QuizId!.Value, UserId = "a", StartedOn = DateTime.UtcNow });
        Assert.Equal(0, (await GetAsync()).Done);

        session.SubmittedOn = session.ArchivedOn = DateTime.UtcNow;
        _context.SaveChanges();
        Assert.Equal(100, (await GetAsync()).Percent);
        Assert.Equal(0, (await GetAsync("b")).Done);
    }

    [Fact]
    public async Task AnExam_CountsWhileItCanBeTakenOrWasTaken()
    {
        var (open, closed, begun, ofAClass) = (Exam(), Exam(open: false), Exam(open: false), Exam(ofAClass: true));
        Attempt(begun, submitted: false);

        var completion = await GetAsync();
        Assert.Equal([open.Id, begun.Id], completion.Counted.Select(s => s.Item.Id));
        Assert.Equal(0, completion.Done);

        Attempt(closed, submitted: true);
        Attempt(open, submitted: true, "b");
        completion = await GetAsync();
        Assert.Equal([open.Id, closed.Id, begun.Id], completion.Counted.Select(s => s.Item.Id));
        Assert.Equal([closed.Id], completion.DoneItems);
        Assert.DoesNotContain(completion.Counted, s => s.Item.Id == ofAClass.Id);
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(SubmissionStatus.Draft, false, true)]
    [InlineData(SubmissionStatus.Submitted, true, true)]
    [InlineData(SubmissionStatus.Graded, true, true)]
    [InlineData(SubmissionStatus.Returned, false, true)]
    public async Task AnAssignment_IsDoneWhenHandedIn_AndNotWhenReturned(SubmissionStatus? status, bool done, bool counted)
    {
        var homework = Homework();
        if (status is { } given)
        {
            Work(homework, given);
        }

        var completion = await GetAsync();

        Assert.Equal((done, counted), (completion.DoneItems.Contains(homework.Id), completion.Total == 1));
    }

    [Fact]
    public async Task AnAssignmentThatTakesNoWork_CountsOnlyWhenDone()
    {
        var closed = Homework(open: false);
        var missed = Homework(dueInHours: -1, allowLate: false);
        var late = Homework(dueInHours: -1);
        var handedIn = Homework(dueInHours: -1, allowLate: false);
        Work(handedIn, SubmissionStatus.Returned);
        Work(handedIn, SubmissionStatus.Submitted, 2);

        var completion = await GetAsync();

        Assert.Equal([late.Id, handedIn.Id], completion.Counted.Select(s => s.Item.Id));
        Assert.Equal([handedIn.Id], completion.DoneItems);
        Assert.DoesNotContain(completion.Counted, s => s.Item.Id == closed.Id || s.Item.Id == missed.Id);
    }

    [Fact]
    public async Task InAnArchivedCourse_WhatTakesNoWorkIsNotAskedFor()
    {
        var material = Material();
        Exam();
        Homework();
        _course.ArchivedOn = DateTime.UtcNow;
        _context.SaveChanges();

        Assert.Equal([material.Id], (await GetAsync()).Counted.Select(s => s.Item.Id));
    }

    [Fact]
    public async Task Next_GoesOnFromTheLastOpened_ThenBackToWhatWasSkipped()
    {
        var (one, two, three, four) = (Material(), Practice(), Material(), Material(_second));

        Assert.Equal(four.Id, NextOf(await OpenAsync(three)));   // on, not back
        Assert.Equal(two.Id, NextOf(await OpenAsync(two)));      // opened, not handed in
        Assert.Equal(one.Id, NextOf(await SkipAsync(four)));     // nothing ahead: the first one skipped

        async Task<CourseCompletion> SkipAsync(CourseItem last)
        {
            await Task.Delay(5);
            return await OpenAsync(last);
        }
    }

    [Fact]
    public async Task WhenEverythingIsDone_ThereIsNoNext()
    {
        var completion = await OpenAsync(Material());

        Assert.Equal((100, null), (completion.Percent, NextOf(completion)));
    }

    [Fact]
    public async Task ThePercent_IsRoundedDown()
    {
        var items = Enumerable.Range(0, 3).Select(_ => Material()).ToList();
        await OpenAsync(items[0]);

        Assert.Equal(66, (await OpenAsync(items[1])).Percent);
    }

    [Fact]
    public async Task TheAnnouncements_DoNotCount()
    {
        var rules = Material(_news);

        var completion = await OpenAsync(rules);

        Assert.Equal((0, 0, null), (completion.Total, completion.Done, NextOf(completion)));
        Assert.Contains(rules.Id, completion.DoneItems);   // still has its mark
    }

    [Fact]
    public async Task Due_IsTheNearestDeadlineAhead_OfWhatIsNotDone()
    {
        var (_, done, far, near) = (Homework(dueInHours: -2), Homework(dueInHours: 1), Homework(dueInHours: 50), Homework(dueInHours: 20));
        Work(done, SubmissionStatus.Submitted);

        Assert.Equal(near.Id, (await GetAsync()).Due!.Item.Id);

        Work(near, SubmissionStatus.Graded);
        Assert.Equal(far.Id, (await GetAsync()).Due!.Item.Id);
    }

    // ---------- a topic locked until its time ----------

    [Fact]
    public async Task ALockedTopic_ShowsItsNameAndDate_AndNothingElse()
    {
        Material();
        var inside = Material(_second);
        _second.Summary = "Какво предстои";
        var time = DateTime.UtcNow.AddDays(3);
        Assert.True((await _courses.SetTopicVisibleFromAsync(_second.Id, time, TestViewers.Teacher("owner"), showLocked: true)).Succeeded);
        Save(new CourseTopic { CourseId = _course.Id, Title = "Трета", Order = 4 });

        foreach (var viewer in new[] { TestViewers.Student("a"), ResourceViewer.Anonymous })
        {
            var course = (await _courses.GetAsync(_course.Id, viewer))!;
            var locked = Assert.Single(course.LockedTopics);
            Assert.Equal(("Втора", 2, time, null, 0), (locked.Title, locked.Number, locked.ShownFrom, locked.Summary, locked.Items.Count));
            Assert.Equal(["Обявления", "Първа", "Трета"], course.Topics.Select(t => t.Title));
            Assert.Equal([0, 1, 2, 3], course.Outline.Select(t => t.Number));
            Assert.Equal([false, false, true, false], course.Outline.Select(course.HasLocked));
        }

        Assert.DoesNotContain(await _context.Resources.VisibleTo(TestViewers.Student("a")).ToListAsync(), r => r.Id == inside.ResourceId);
        Assert.Single((await GetAsync()).Counted);
        var teacher = (await _courses.GetAsync(_course.Id, TestViewers.Teacher("owner")))!;
        Assert.Empty(teacher.LockedTopics);
        Assert.Equal([false, false, true, false], teacher.Topics.Select(t => t.IsLocked));
        Assert.Single((await _courses.GetAsync(_course.Id, TestViewers.Teacher("owner"), new CoursePreview()))!.LockedTopics);
    }

    [Fact]
    public async Task ALockedTopicOfAGroup_IsNamedOnlyToIt()
    {
        var group = Save(new CourseGroup { CourseId = _course.Id, Name = "Група А" });
        _course.Members.Single(m => m.UserId == "a").GroupId = group.Id;
        _second.Groups.Add(group);
        (_second.VisibleFrom, _second.ShowLocked) = (DateTime.UtcNow.AddDays(1), true);
        _context.SaveChanges();

        Assert.Single((await ViewAsync()).LockedTopics);
        Assert.Empty((await ViewAsync("b")).LockedTopics);
        Assert.Empty((await _courses.GetAsync(_course.Id, ResourceViewer.Anonymous))!.LockedTopics);
    }

    [Fact]
    public async Task Locked_LastsUntilTheTime_AndGoesWithIt()
    {
        var owner = TestViewers.Teacher("owner");
        var time = DateTime.UtcNow.AddDays(1);
        async Task<bool> LockedAsync() => (await ViewAsync()).LockedTopics.Count == 1;

        await _courses.SetTopicVisibleFromAsync(_second.Id, time, owner, showLocked: true);
        Assert.True(await LockedAsync());
        await _courses.SetTopicVisibleFromAsync(_second.Id, time, owner);
        Assert.False(await LockedAsync());

        await _courses.SetTopicVisibleFromAsync(_second.Id, time, owner, showLocked: true);
        await _courses.SetTopicHiddenAsync(_second.Id, true, owner);
        Assert.False(_second.ShowLocked);
        Assert.False(await LockedAsync());

        await _courses.SetTopicVisibleFromAsync(_second.Id, DateTime.UtcNow.AddDays(-1), owner, showLocked: true);
        Assert.False(_second.ShowLocked);
        Assert.Equal(3, (await ViewAsync()).Topics.Count);

        // The time has come: an ordinary topic
        (_second.VisibleFrom, _second.ShowLocked) = (DateTime.UtcNow.AddMinutes(-1), true);
        _context.SaveChanges();
        Assert.False(await LockedAsync());
        Assert.Equal(3, (await ViewAsync()).Topics.Count);
    }

    [Fact]
    public async Task TheAnnouncements_AreNeverLocked()
    {
        await _courses.SetTopicVisibleFromAsync(_news.Id, DateTime.UtcNow.AddDays(1), TestViewers.Teacher("owner"), showLocked: true);

        Assert.False(_news.ShowLocked);
        Assert.Empty((await ViewAsync()).LockedTopics);
    }
}
