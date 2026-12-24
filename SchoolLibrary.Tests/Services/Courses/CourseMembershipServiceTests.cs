using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

public class CourseMembershipServiceTests
{
    private const string Owner = "owner";
    private const string CoTeacher = "co-teacher";
    private const string Student = "student";
    private const string OtherTeacher = "other-teacher";
    private const string NewStudent = "new-student";
    private const string Parent = "parent";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseMembershipService _service;

    public CourseMembershipServiceTests()
    {
        _service = new CourseMembershipService(_context);
        _context.Roles.Add(new IdentityRole { Id = Roles.Teacher, Name = Roles.Teacher });
        _context.Roles.Add(new IdentityRole { Id = Roles.Student, Name = Roles.Student });
        AddUser(Owner, "Мария", "Петрова", teacher: true);
        AddUser(CoTeacher, "Георги", "Иванов", teacher: true);
        AddUser(OtherTeacher, "Елена", "Стоянова", teacher: true);
        AddUser(Student, "Иван", "Колев");
        AddUser(NewStudent, "Анна", "Димитрова");
        AddUser(Parent, "Петър", "Колев");
        _context.SaveChanges();
    }

    private void AddUser(string id, string first, string last, bool teacher = false)
    {
        _context.Users.Add(new ApplicationUser { Id = id, FirstName = first, LastName = last, Email = id + "@example.com", UserName = id });
        _context.UserRoles.Add(new IdentityUserRole<string> { UserId = id, RoleId = teacher ? Roles.Teacher : Roles.Student });
    }

    private static ResourceViewer OwnerViewer => TestViewers.Teacher(Owner);
    private static ResourceViewer CoTeacherViewer => TestViewers.Teacher(CoTeacher);
    private static ResourceViewer StudentViewer => TestViewers.Student(Student);

    private Course AddCourse(CourseAccess access = CourseAccess.Private, bool archived = false, string? code = null,
        bool requireApproval = false, bool hidden = false)
    {
        var license = new License { Name = "CC BY 4.0" };
        var course = new Course
        {
            Title = "Курс",
            Access = access,
            OwnerId = Owner,
            License = access == CourseAccess.Private ? null : license,
            CreatedOn = DateTime.UtcNow,
            ArchivedOn = archived ? DateTime.UtcNow : null,
            EnrollCode = code,
            RequireApproval = requireApproval,
            IsHiddenByAdmin = hidden
        };
        course.Members.Add(new CourseMember { UserId = CoTeacher, Role = CourseRole.Teacher, JoinedOn = DateTime.UtcNow });
        course.Members.Add(new CourseMember { UserId = Student, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        _context.Courses.Add(course);
        _context.SaveChanges();
        return course;
    }

    private CourseMember? Member(int courseId, string userId) =>
        _context.CourseMembers.AsNoTracking().FirstOrDefault(m => m.CourseId == courseId && m.UserId == userId);

    // ---------- The list ----------

    [Fact]
    public async Task GetMembers_GroupsTeachersStudentsAndPending()
    {
        var course = AddCourse();
        _context.CourseMembers.Add(new CourseMember { CourseId = course.Id, UserId = NewStudent, Status = CourseMemberStatus.Pending, JoinedOn = DateTime.UtcNow });
        _context.SaveChanges();

        var result = await _service.GetMembersAsync(course.Id, OwnerViewer);

        Assert.True(result.Succeeded);
        var view = result.Value!;
        Assert.Equal("Мария Петрова", view.OwnerName);
        Assert.Equal(new[] { CoTeacher }, view.Teachers.Select(m => m.UserId));
        Assert.Equal(new[] { Student }, view.Students.Select(m => m.UserId));
        Assert.Equal(new[] { NewStudent }, view.Pending.Select(m => m.UserId));
        Assert.True(view.CanManageStudents);
        Assert.True(view.CanManageTeachers);
        Assert.False(view.CanTransfer);
    }

    [Fact]
    public async Task GetMembers_CoTeacherManagesStudentsButNotTeachers()
    {
        var course = AddCourse();

        var view = (await _service.GetMembersAsync(course.Id, CoTeacherViewer)).Value!;

        Assert.True(view.CanManageStudents);
        Assert.False(view.CanManageTeachers);
    }

    [Fact]
    public async Task GetMembers_AdministratorReadsAndTransfers()
    {
        var course = AddCourse();

        var view = (await _service.GetMembersAsync(course.Id, TestViewers.Administrator())).Value!;

        Assert.False(view.CanManageStudents);
        Assert.True(view.CanTransfer);
    }

    [Fact]
    public async Task GetMembers_ClassmatesDoNotSeeTheList()
    {
        var course = AddCourse();

        var result = await _service.GetMembersAsync(course.Id, StudentViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task GetMembers_StrangerDoesNotLearnThePrivateCourseExists()
    {
        var course = AddCourse();

        var result = await _service.GetMembersAsync(course.Id, TestViewers.Teacher(OtherTeacher));

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task GetMembers_ArchivedCourseIsReadOnly()
    {
        var course = AddCourse(archived: true);

        var view = (await _service.GetMembersAsync(course.Id, OwnerViewer)).Value!;

        Assert.True(view.IsArchived);
        Assert.False(view.CanManageStudents);
        Assert.False(view.CanManageTeachers);
    }

    // ---------- Searching ----------

    [Theory]
    [InlineData("анна", NewStudent)]
    [InlineData("Димитрова Анна", NewStudent)]
    [InlineData("NEW-STUDENT@example", NewStudent)]
    public async Task FindCandidates_ByNameOrEmail(string text, string expected)
    {
        var course = AddCourse();

        var result = await _service.FindCandidatesAsync(course.Id, text, CourseRole.Student, 1, OwnerViewer);

        Assert.Equal(new[] { expected }, result.Value!.Items.Select(c => c.UserId));
    }

    [Fact]
    public async Task FindCandidates_LeavesOutOwnerAndMembers()
    {
        var course = AddCourse();

        var result = await _service.FindCandidatesAsync(course.Id, "example.com", CourseRole.Student, 1, OwnerViewer);

        Assert.Equal(new[] { NewStudent, Parent, OtherTeacher }.Order(), result.Value!.Items.Select(c => c.UserId).Order());
    }

    [Fact]
    public async Task FindCandidates_ForTeachersOnlyTeacherAccountsAndStudentsCanBePromoted()
    {
        var course = AddCourse();
        _context.UserRoles.Add(new IdentityUserRole<string> { UserId = Student, RoleId = Roles.Teacher });
        _context.SaveChanges();

        var result = await _service.FindCandidatesAsync(course.Id, "example.com", CourseRole.Teacher, 1, OwnerViewer);

        Assert.Equal(new[] { OtherTeacher, Student }.Order(), result.Value!.Items.Select(c => c.UserId).Order());
        Assert.All(result.Value.Items, c => Assert.True(c.IsTeacher));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" а ")]
    public async Task FindCandidates_ShortTextShowsNobody(string? text)
    {
        var course = AddCourse();

        var result = await _service.FindCandidatesAsync(course.Id, text, CourseRole.Student, 1, OwnerViewer);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Value!.Items);
        Assert.Equal(0, result.Value.TotalCount);
    }

    [Fact]
    public async Task FindCandidates_PagesTheResults()
    {
        var course = AddCourse();
        for (var i = 0; i < 12; i++)
        {
            AddUser($"pupil-{i:D2}", "Ученик", $"Номер {i:D2}");
        }

        _context.SaveChanges();

        var second = await _service.FindCandidatesAsync(course.Id, "ученик", CourseRole.Student, 2, OwnerViewer);

        Assert.Equal(12, second.Value!.TotalCount);
        Assert.Equal(2, second.Value.Page);
        Assert.Equal(2, second.Value.Items.Count);
    }

    [Fact]
    public async Task FindCandidates_CoTeacherCannotSearchForTeachers()
    {
        var course = AddCourse();

        var result = await _service.FindCandidatesAsync(course.Id, "елена", CourseRole.Teacher, 1, CoTeacherViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task FindCandidates_AdministratorSearchesTeachersToTransfer()
    {
        var course = AddCourse(archived: true);

        var teachers = await _service.FindCandidatesAsync(course.Id, "елена", CourseRole.Teacher, 1, TestViewers.Administrator());
        var students = await _service.FindCandidatesAsync(course.Id, "анна", CourseRole.Student, 1, TestViewers.Administrator());

        Assert.Equal(new[] { OtherTeacher }, teachers.Value!.Items.Select(c => c.UserId));
        Assert.Equal(ServiceError.Forbidden, students.Error);
    }

    [Fact]
    public async Task FindCandidates_StudentCannotSearch()
    {
        var course = AddCourse();

        var result = await _service.FindCandidatesAsync(course.Id, "анна", CourseRole.Student, 1, StudentViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    // ---------- Adding ----------

    [Fact]
    public async Task AddMembers_AddsActiveStudentsAndSkipsPresentOnes()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { NewStudent, Parent, Student, Owner, NewStudent }, CourseRole.Student, CoTeacherViewer);

        Assert.Equal(2, result.Value);
        Assert.Equal(CourseMemberStatus.Active, Member(course.Id, NewStudent)!.Status);
        Assert.Equal(CourseRole.Student, Member(course.Id, Parent)!.Role);
        Assert.Null(Member(course.Id, Owner));
    }

    [Fact]
    public async Task AddMembers_ApprovesAPendingRequest()
    {
        var course = AddCourse();
        _context.CourseMembers.Add(new CourseMember { CourseId = course.Id, UserId = NewStudent, Status = CourseMemberStatus.Pending, JoinedOn = DateTime.UtcNow });
        _context.SaveChanges();

        var result = await _service.AddMembersAsync(course.Id, new[] { NewStudent }, CourseRole.Student, OwnerViewer);

        Assert.Equal(1, result.Value);
        Assert.Equal(CourseMemberStatus.Active, Member(course.Id, NewStudent)!.Status);
    }

    [Fact]
    public async Task AddMembers_OwnerAddsATeacher()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { OtherTeacher }, CourseRole.Teacher, OwnerViewer);

        Assert.Equal(1, result.Value);
        Assert.Equal(CourseRole.Teacher, Member(course.Id, OtherTeacher)!.Role);
    }

    [Fact]
    public async Task AddMembers_StudentWithTeacherAccountIsPromoted()
    {
        var course = AddCourse();
        _context.UserRoles.Add(new IdentityUserRole<string> { UserId = Student, RoleId = Roles.Teacher });
        Member(course.Id, Student)!.Group = new CourseGroup { Name = "А", CourseId = course.Id };
        _context.SaveChanges();

        var result = await _service.AddMembersAsync(course.Id, new[] { Student }, CourseRole.Teacher, OwnerViewer);

        Assert.Equal(1, result.Value);
        Assert.Equal((CourseRole.Teacher, null), (Member(course.Id, Student)!.Role, Member(course.Id, Student)!.GroupId));
    }

    [Fact]
    public async Task AddMembers_TeacherIsNotMadeAStudent()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { CoTeacher }, CourseRole.Student, OwnerViewer);

        Assert.Equal(0, result.Value);
        Assert.Equal(CourseRole.Teacher, Member(course.Id, CoTeacher)!.Role);
    }

    [Fact]
    public async Task AddMembers_OnlyTeacherAccountsBecomeTeachers()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { OtherTeacher, Parent }, CourseRole.Teacher, OwnerViewer);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Null(Member(course.Id, OtherTeacher));
    }

    [Fact]
    public async Task AddMembers_CoTeacherCannotAddTeachers()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { OtherTeacher }, CourseRole.Teacher, CoTeacherViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task AddMembers_UnknownUserAddsNobody()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { NewStudent, "nobody" }, CourseRole.Student, OwnerViewer);

        Assert.Equal(ServiceError.NotFound, result.Error);
        Assert.Null(Member(course.Id, NewStudent));
    }

    [Fact]
    public async Task AddMembers_NoUsersIsInvalid()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { " ", "" }, CourseRole.Student, OwnerViewer);

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task AddMembers_UnknownRoleIsInvalid()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { NewStudent }, (CourseRole)7, OwnerViewer);

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task AddMembers_ArchivedCourseRefuses()
    {
        var course = AddCourse(archived: true);

        var result = await _service.AddMembersAsync(course.Id, new[] { NewStudent }, CourseRole.Student, OwnerViewer);

        Assert.Equal(ServiceError.Conflict, result.Error);
    }

    [Fact]
    public async Task AddMembers_AdministratorDoesNotEditMembers()
    {
        var course = AddCourse();

        var result = await _service.AddMembersAsync(course.Id, new[] { NewStudent }, CourseRole.Student, TestViewers.Administrator());

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    // ---------- Removing and approving ----------

    [Fact]
    public async Task RemoveMember_CoTeacherRemovesAStudent()
    {
        var course = AddCourse();

        var result = await _service.RemoveMemberAsync(course.Id, Student, CoTeacherViewer);

        Assert.True(result.Succeeded);
        Assert.Null(Member(course.Id, Student));
    }

    [Fact]
    public async Task RemoveMember_OnlyTheOwnerRemovesATeacher()
    {
        var course = AddCourse();
        _context.CourseMembers.Add(new CourseMember { CourseId = course.Id, UserId = OtherTeacher, Role = CourseRole.Teacher, JoinedOn = DateTime.UtcNow });
        _context.SaveChanges();

        var byCoTeacher = await _service.RemoveMemberAsync(course.Id, OtherTeacher, CoTeacherViewer);
        var byOwner = await _service.RemoveMemberAsync(course.Id, OtherTeacher, OwnerViewer);

        Assert.Equal(ServiceError.Forbidden, byCoTeacher.Error);
        Assert.True(byOwner.Succeeded);
        Assert.Null(Member(course.Id, OtherTeacher));
    }

    [Fact]
    public async Task RemoveMember_OwnerCannotBeRemoved()
    {
        var course = AddCourse();

        var result = await _service.RemoveMemberAsync(course.Id, Owner, CoTeacherViewer);

        Assert.Equal(ServiceError.Conflict, result.Error);
    }

    [Fact]
    public async Task RemoveMember_NotAMember()
    {
        var course = AddCourse();

        var result = await _service.RemoveMemberAsync(course.Id, NewStudent, OwnerViewer);

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task RemoveMember_StudentCannotRemoveOthers()
    {
        var course = AddCourse();

        var result = await _service.RemoveMemberAsync(course.Id, CoTeacher, StudentViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task Approve_LetsOnlyPendingStudentsIn()
    {
        var course = AddCourse();
        _context.CourseMembers.Add(new CourseMember { CourseId = course.Id, UserId = NewStudent, Status = CourseMemberStatus.Pending, JoinedOn = DateTime.UtcNow });
        _context.CourseMembers.Add(new CourseMember { CourseId = course.Id, UserId = Parent, Status = CourseMemberStatus.Pending, JoinedOn = DateTime.UtcNow });
        _context.SaveChanges();

        var result = await _service.ApproveAsync(course.Id, new[] { NewStudent, Student, "nobody" }, CoTeacherViewer);

        Assert.Equal(1, result.Value);
        Assert.Equal(CourseMemberStatus.Active, Member(course.Id, NewStudent)!.Status);
        Assert.Equal(CourseMemberStatus.Pending, Member(course.Id, Parent)!.Status);
    }

    // ---------- The code ----------

    [Fact]
    public async Task SetCode_GivesANewCodeAndTurnsItOff()
    {
        var course = AddCourse(code: "OLDCODE1");

        var created = await _service.SetCodeAsync(course.Id, true, CoTeacherViewer);

        Assert.True(created.Succeeded);
        Assert.Equal(CourseMembershipService.CodeLength, created.Value!.Length);
        Assert.NotEqual("OLDCODE1", created.Value);
        Assert.Equal(created.Value, _context.Courses.AsNoTracking().Single().EnrollCode);

        var off = await _service.SetCodeAsync(course.Id, false, CoTeacherViewer);

        Assert.Null(off.Value);
        Assert.Null(_context.Courses.AsNoTracking().Single().EnrollCode);
    }

    [Fact]
    public async Task SetCode_StudentCannot()
    {
        var course = AddCourse();

        var result = await _service.SetCodeAsync(course.Id, true, StudentViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task SetRequireApproval_Changes()
    {
        var course = AddCourse();

        var result = await _service.SetRequireApprovalAsync(course.Id, true, OwnerViewer);

        Assert.True(result.Succeeded);
        Assert.True(_context.Courses.AsNoTracking().Single().RequireApproval);
    }

    [Theory]
    [InlineData("abcd2345")]
    [InlineData(" ABCD-2345 ")]
    [InlineData("abcd 2345")]
    public async Task JoinByCode_JoinsAsActiveStudent(string typed)
    {
        var course = AddCourse(code: "ABCD2345");

        var result = await _service.JoinByCodeAsync(typed, TestViewers.Student(NewStudent));

        Assert.True(result.Succeeded);
        Assert.Equal(course.Id, result.Value!.CourseId);
        Assert.False(result.Value.IsPending);
        var member = Member(course.Id, NewStudent)!;
        Assert.Equal(CourseRole.Student, member.Role);
        Assert.Equal(CourseMemberStatus.Active, member.Status);
    }

    [Fact]
    public async Task JoinByCode_WaitsForApprovalWhenAsked()
    {
        var course = AddCourse(code: "ABCD2345", requireApproval: true);

        var result = await _service.JoinByCodeAsync("ABCD2345", TestViewers.Parent(Parent));

        Assert.True(result.Value!.IsPending);
        Assert.Equal(CourseMemberStatus.Pending, Member(course.Id, Parent)!.Status);
    }

    [Fact]
    public async Task JoinByCode_TeacherAccountJoinsAsStudent()
    {
        var course = AddCourse(code: "ABCD2345");

        await _service.JoinByCodeAsync("ABCD2345", TestViewers.Teacher(OtherTeacher));

        Assert.Equal(CourseRole.Student, Member(course.Id, OtherTeacher)!.Role);
    }

    [Fact]
    public async Task JoinByCode_MemberAgainChangesNothing()
    {
        var course = AddCourse(code: "ABCD2345");

        var result = await _service.JoinByCodeAsync("ABCD2345", CoTeacherViewer);

        Assert.True(result.Succeeded);
        Assert.Equal(CourseRole.Teacher, Member(course.Id, CoTeacher)!.Role);
        Assert.Equal(2, _context.CourseMembers.Count());
    }

    [Theory]
    [InlineData("WRONG234")]
    [InlineData("ABCD2345ABCD2345")]
    public async Task JoinByCode_UnknownCode(string code)
    {
        AddCourse(code: "ABCD2345");

        var result = await _service.JoinByCodeAsync(code, TestViewers.Student(NewStudent));

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" - ")]
    public async Task JoinByCode_EmptyCode(string? code)
    {
        var result = await _service.JoinByCodeAsync(code, TestViewers.Student(NewStudent));

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task JoinByCode_GuestMustSignIn()
    {
        AddCourse(code: "ABCD2345");

        var result = await _service.JoinByCodeAsync("ABCD2345", ResourceViewer.Anonymous);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task JoinByCode_HiddenCourseIsNotFound()
    {
        AddCourse(code: "ABCD2345", hidden: true);

        var result = await _service.JoinByCodeAsync("ABCD2345", TestViewers.Student(NewStudent));

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task JoinByCode_ArchivedCourseRefusesNewStudents()
    {
        var course = AddCourse(code: "ABCD2345", archived: true);

        var result = await _service.JoinByCodeAsync("ABCD2345", TestViewers.Student(NewStudent));

        Assert.Equal(ServiceError.Conflict, result.Error);
        Assert.Null(Member(course.Id, NewStudent));
    }

    // ---------- Joining freely and leaving ----------

    [Theory]
    [InlineData(CourseAccess.Open)]
    [InlineData(CourseAccess.Public)]
    public async Task Join_OpenAndPublicCoursesTakeVisitorsAtOnce(CourseAccess access)
    {
        var course = AddCourse(access, requireApproval: true);

        var result = await _service.JoinAsync(course.Id, TestViewers.Parent(Parent));

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.IsPending);
        Assert.Equal(CourseMemberStatus.Active, Member(course.Id, Parent)!.Status);
    }

    [Fact]
    public async Task Join_PrivateCourseIsNotFound()
    {
        var course = AddCourse();

        var result = await _service.JoinAsync(course.Id, TestViewers.Student(NewStudent));

        Assert.Equal(ServiceError.NotFound, result.Error);
        Assert.Null(Member(course.Id, NewStudent));
    }

    [Fact]
    public async Task Join_ArchivedCourseRefuses()
    {
        var course = AddCourse(CourseAccess.Open, archived: true);

        var result = await _service.JoinAsync(course.Id, TestViewers.Student(NewStudent));

        Assert.Equal(ServiceError.Conflict, result.Error);
    }

    [Fact]
    public async Task Join_GuestMustSignIn()
    {
        var course = AddCourse(CourseAccess.Public);

        var result = await _service.JoinAsync(course.Id, ResourceViewer.Anonymous);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task Join_MemberAlreadyIn()
    {
        var course = AddCourse(CourseAccess.Open);

        var result = await _service.JoinAsync(course.Id, StudentViewer);

        Assert.True(result.Succeeded);
        Assert.Equal(2, _context.CourseMembers.Count());
    }

    [Fact]
    public async Task Leave_StudentLeaves()
    {
        var course = AddCourse();

        var result = await _service.LeaveAsync(course.Id, StudentViewer);

        Assert.True(result.Succeeded);
        Assert.Null(Member(course.Id, Student));
    }

    [Fact]
    public async Task Leave_WorksInAnArchivedCourse()
    {
        var course = AddCourse(archived: true);

        var result = await _service.LeaveAsync(course.Id, CoTeacherViewer);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task Leave_OwnerCannotLeave()
    {
        var course = AddCourse();

        var result = await _service.LeaveAsync(course.Id, OwnerViewer);

        Assert.Equal(ServiceError.Conflict, result.Error);
    }

    [Fact]
    public async Task Leave_NotAMember()
    {
        var course = AddCourse();

        var result = await _service.LeaveAsync(course.Id, TestViewers.Student(NewStudent));

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    // ---------- Transfer ----------

    [Fact]
    public async Task Transfer_NewOwnerAndThePreviousStaysAsTeacher()
    {
        var course = AddCourse();

        var result = await _service.TransferAsync(course.Id, CoTeacher, TestViewers.Administrator());

        Assert.True(result.Succeeded);
        Assert.Equal(CoTeacher, _context.Courses.AsNoTracking().Single().OwnerId);
        Assert.Null(Member(course.Id, CoTeacher));
        Assert.Equal(CourseRole.Teacher, Member(course.Id, Owner)!.Role);
    }

    [Fact]
    public async Task Transfer_ToATeacherOutsideTheCourse()
    {
        var course = AddCourse();

        var result = await _service.TransferAsync(course.Id, OtherTeacher, TestViewers.Administrator());

        Assert.True(result.Succeeded);
        Assert.Equal(OtherTeacher, _context.Courses.AsNoTracking().Single().OwnerId);
    }

    [Fact]
    public async Task Transfer_CourseWithoutOwnerGetsOne()
    {
        var course = AddCourse();
        course.OwnerId = null;
        _context.SaveChanges();

        var result = await _service.TransferAsync(course.Id, OtherTeacher, TestViewers.Administrator());

        Assert.True(result.Succeeded);
        Assert.Equal(2, _context.CourseMembers.Count());
    }

    [Fact]
    public async Task Transfer_OnlyToTeacherAccounts()
    {
        var course = AddCourse();

        var result = await _service.TransferAsync(course.Id, Parent, TestViewers.Administrator());

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal(Owner, _context.Courses.AsNoTracking().Single().OwnerId);
    }

    [Fact]
    public async Task Transfer_UnknownUser()
    {
        var course = AddCourse();

        var result = await _service.TransferAsync(course.Id, "nobody", TestViewers.Administrator());

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task Transfer_OnlyAdministrators()
    {
        var course = AddCourse();

        var result = await _service.TransferAsync(course.Id, CoTeacher, OwnerViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Theory]
    [InlineData(" ab-cd 12 ", "ABCD12")]
    [InlineData(null, "")]
    public void NormalizeCode_UpperWithoutSpacesAndDashes(string? typed, string expected)
    {
        Assert.Equal(expected, CourseMembershipService.NormalizeCode(typed));
    }
}
