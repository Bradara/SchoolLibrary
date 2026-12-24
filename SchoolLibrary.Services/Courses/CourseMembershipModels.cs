using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Services.Courses;

/// <summary>One member of a course, as its teachers see them.</summary>
public record CourseMemberView(
    string UserId,
    string FullName,
    string? Email,
    CourseRole Role,
    CourseMemberStatus Status,
    DateTime JoinedOn,
    int? GroupId = null);

/// <summary>The members of a course with what the viewer may do with them.</summary>
public record CourseMembersView(
    int CourseId,
    string Title,
    CourseViewerRole Role,
    string? OwnerId,
    string? OwnerName,
    string? EnrollCode,
    bool RequireApproval,
    bool IsArchived,
    bool CanManageStudents,
    bool CanManageTeachers,
    bool CanTransfer,
    IReadOnlyList<CourseMemberView> Teachers,
    IReadOnlyList<CourseMemberView> Students,
    IReadOnlyList<CourseMemberView> Pending,
    IReadOnlyList<CourseGroupView> Groups);

/// <summary>A user who can be added to a course, found by name or e-mail.</summary>
public record CourseCandidate(string UserId, string FullName, string? Email, bool IsTeacher);

/// <summary>The outcome of entering a code or joining an open course.</summary>
public record CourseJoinResult(int CourseId, bool IsPending);
