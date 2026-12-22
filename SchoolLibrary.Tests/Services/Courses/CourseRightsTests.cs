using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

public class CourseRightsTests
{
    private const string Owner = "owner";
    private const string User = "user";

    private static Course NewCourse(CourseAccess access, bool hidden = false, bool archived = false) => new()
    {
        Id = 7,
        Title = "Курс",
        Access = access,
        OwnerId = Owner,
        IsHiddenByAdmin = hidden,
        ArchivedOn = archived ? DateTime.UtcNow : null
    };

    private static CourseMember Member(CourseRole role, CourseMemberStatus status = CourseMemberStatus.Active, string user = User, int courseId = 7) =>
        new() { CourseId = courseId, UserId = user, Role = role, Status = status };

    [Theory]
    [InlineData(CourseAccess.Private, CourseViewerRole.None)]
    [InlineData(CourseAccess.Open, CourseViewerRole.None)]
    [InlineData(CourseAccess.Public, CourseViewerRole.Guest)]
    public void AGuest_SeesOnlyPublicCourses(CourseAccess access, CourseViewerRole expected)
    {
        Assert.Equal(expected, CourseRights.RoleOf(NewCourse(access), ResourceViewer.Anonymous, null));
    }

    [Theory]
    [InlineData(CourseAccess.Private, CourseViewerRole.None)]
    [InlineData(CourseAccess.Open, CourseViewerRole.Visitor)]
    [InlineData(CourseAccess.Public, CourseViewerRole.Visitor)]
    public void ASignedInNonMember_SeesOpenAndPublicCourses_EvenATeacher(CourseAccess access, CourseViewerRole expected)
    {
        Assert.Equal(expected, CourseRights.RoleOf(NewCourse(access), TestViewers.Student(User), null));
        Assert.Equal(expected, CourseRights.RoleOf(NewCourse(access), TestViewers.Teacher(User), null));
    }

    [Theory]
    [InlineData(CourseRole.Student, CourseMemberStatus.Active, CourseViewerRole.Student)]
    [InlineData(CourseRole.Student, CourseMemberStatus.Pending, CourseViewerRole.Pending)]
    [InlineData(CourseRole.Teacher, CourseMemberStatus.Active, CourseViewerRole.Teacher)]
    public void AMember_GetsTheRoleOfTheMembership(CourseRole role, CourseMemberStatus status, CourseViewerRole expected)
    {
        var course = NewCourse(CourseAccess.Private);

        Assert.Equal(expected, CourseRights.RoleOf(course, TestViewers.Student(User), Member(role, status)));
    }

    [Fact]
    public void TheOwner_AndAnAdministrator_AreRecognized()
    {
        var course = NewCourse(CourseAccess.Private);

        Assert.Equal(CourseViewerRole.Owner, CourseRights.RoleOf(course, TestViewers.Teacher(Owner), null));
        Assert.Equal(CourseViewerRole.Administrator, CourseRights.RoleOf(course, TestViewers.Administrator(), null));
    }

    [Fact]
    public void AMembershipOfAnotherUserOrCourse_IsIgnored()
    {
        var course = NewCourse(CourseAccess.Private);

        Assert.Equal(CourseViewerRole.None, CourseRights.RoleOf(course, TestViewers.Student(User), Member(CourseRole.Teacher, user: "someone")));
        Assert.Equal(CourseViewerRole.None, CourseRights.RoleOf(course, TestViewers.Student(User), Member(CourseRole.Teacher, courseId: 8)));
    }

    [Fact]
    public void AHiddenCourse_IsSeenOnlyByItsTeachersAndAdministrators()
    {
        var course = NewCourse(CourseAccess.Public, hidden: true);

        Assert.Equal(CourseViewerRole.None, CourseRights.RoleOf(course, ResourceViewer.Anonymous, null));
        Assert.Equal(CourseViewerRole.None, CourseRights.RoleOf(course, TestViewers.Student(User), Member(CourseRole.Student)));
        Assert.Equal(CourseViewerRole.Teacher, CourseRights.RoleOf(course, TestViewers.Teacher(User), Member(CourseRole.Teacher)));
        Assert.Equal(CourseViewerRole.Owner, CourseRights.RoleOf(course, TestViewers.Teacher(Owner), null));
        Assert.Equal(CourseViewerRole.Administrator, CourseRights.RoleOf(course, TestViewers.Administrator(), null));
    }

    [Theory]
    [InlineData(CourseAccess.Private, CourseViewerRole.Pending, false)]
    [InlineData(CourseAccess.Open, CourseViewerRole.Visitor, false)]
    [InlineData(CourseAccess.Open, CourseViewerRole.Pending, false)]
    [InlineData(CourseAccess.Public, CourseViewerRole.Guest, true)]
    [InlineData(CourseAccess.Public, CourseViewerRole.Visitor, true)]
    [InlineData(CourseAccess.Public, CourseViewerRole.Pending, true)]
    [InlineData(CourseAccess.Private, CourseViewerRole.Student, true)]
    [InlineData(CourseAccess.Private, CourseViewerRole.Administrator, true)]
    [InlineData(CourseAccess.Private, CourseViewerRole.None, false)]
    public void TheContent_IsForMembers_OrForEveryoneInAPublicCourse(CourseAccess access, CourseViewerRole role, bool expected)
    {
        Assert.Equal(expected, CourseRights.CanSeeContent(NewCourse(access), role));
    }

    [Theory]
    [InlineData(CourseViewerRole.Owner, true, true, true)]
    [InlineData(CourseViewerRole.Teacher, true, false, false)]
    [InlineData(CourseViewerRole.Administrator, false, false, true)]
    [InlineData(CourseViewerRole.Student, false, false, false)]
    [InlineData(CourseViewerRole.Visitor, false, false, false)]
    public void WhoEdits_AndWhoManages(CourseViewerRole role, bool content, bool settings, bool manage)
    {
        var course = NewCourse(CourseAccess.Private);

        Assert.Equal(content, CourseRights.CanEditContent(course, role));
        Assert.Equal(settings, CourseRights.CanEditSettings(course, role));
        Assert.Equal(manage, CourseRights.CanManage(role));
    }

    [Fact]
    public void AnArchivedCourse_IsReadOnly_ButCanStillBeManaged()
    {
        var course = NewCourse(CourseAccess.Private, archived: true);

        Assert.False(CourseRights.CanEditContent(course, CourseViewerRole.Owner));
        Assert.False(CourseRights.CanEditSettings(course, CourseViewerRole.Owner));
        Assert.True(CourseRights.CanManage(CourseViewerRole.Owner));
    }

    [Theory]
    [InlineData(CourseViewerRole.Teacher, true)]
    [InlineData(CourseViewerRole.Owner, true)]
    [InlineData(CourseViewerRole.Administrator, true)]
    [InlineData(CourseViewerRole.Student, false)]
    [InlineData(CourseViewerRole.Guest, false)]
    public void OnlyTheTeachersAndAdministrators_SeeHiddenThings(CourseViewerRole role, bool expected)
    {
        Assert.Equal(expected, CourseRights.SeesHidden(role));
    }

    [Theory]
    [InlineData(CourseAccess.Open, false, true)]
    [InlineData(CourseAccess.Public, false, true)]
    [InlineData(CourseAccess.Public, true, false)]
    public void AVisitor_JoinsAnOpenOrPublicCourse_UnlessItIsArchived(CourseAccess access, bool archived, bool expected)
    {
        Assert.Equal(expected, CourseRights.CanJoinFreely(NewCourse(access, archived: archived), CourseViewerRole.Visitor));
    }

    [Fact]
    public void AStudentAlreadyIn_DoesNotJoinAgain()
    {
        Assert.False(CourseRights.CanJoinFreely(NewCourse(CourseAccess.Open), CourseViewerRole.Student));
    }

    [Fact]
    public void VisibleTo_MatchesTheRolesInSql()
    {
        using var context = TestDbContextFactory.Create();
        var courses = new[]
        {
            NewList("private", CourseAccess.Private),
            NewList("open", CourseAccess.Open),
            NewList("public", CourseAccess.Public),
            NewList("hidden-public", CourseAccess.Public, hidden: true),
            NewList("private-member", CourseAccess.Private, member: Member(CourseRole.Student, courseId: 0)),
            NewList("private-pending", CourseAccess.Private, member: Member(CourseRole.Student, CourseMemberStatus.Pending, courseId: 0)),
            NewList("hidden-member", CourseAccess.Private, hidden: true, member: Member(CourseRole.Student, courseId: 0)),
            NewList("hidden-teacher", CourseAccess.Private, hidden: true, member: Member(CourseRole.Teacher, courseId: 0)),
            NewList("own", CourseAccess.Private, owner: User)
        };
        context.Courses.AddRange(courses);
        context.SaveChanges();

        string[] Titles(ResourceViewer viewer) => context.Courses.VisibleTo(viewer).Select(c => c.Title).OrderBy(t => t).ToArray();

        Assert.Equal(new[] { "public" }, Titles(ResourceViewer.Anonymous));
        Assert.Equal(new[] { "hidden-teacher", "open", "own", "private-member", "private-pending", "public" }, Titles(TestViewers.Student(User)));
        Assert.Equal(new[] { "open", "public" }, Titles(TestViewers.Teacher("stranger")));
        Assert.Equal(courses.Length, Titles(TestViewers.Administrator()).Length);

        // The SQL agrees with the rules in memory for every course and viewer
        foreach (var viewer in new[] { ResourceViewer.Anonymous, TestViewers.Student(User), TestViewers.Teacher("stranger"), TestViewers.Administrator() })
        {
            var expected = courses
                .Where(c => CourseRights.CanSeeCourse(CourseRights.RoleOf(c, viewer, c.Members.FirstOrDefault(m => m.UserId == viewer.UserId))))
                .Select(c => c.Title).OrderBy(t => t).ToArray();
            Assert.Equal(expected, Titles(viewer));
        }
    }

    private static Course NewList(string title, CourseAccess access, bool hidden = false, CourseMember? member = null, string owner = Owner)
    {
        var course = new Course
        {
            Title = title,
            Access = access,
            OwnerId = owner,
            IsHiddenByAdmin = hidden,
            LicenseId = access == CourseAccess.Private ? null : 1,
            CreatedOn = DateTime.UtcNow
        };
        if (member != null)
        {
            member.JoinedOn = DateTime.UtcNow;
            course.Members.Add(member);
        }

        return course;
    }
}
