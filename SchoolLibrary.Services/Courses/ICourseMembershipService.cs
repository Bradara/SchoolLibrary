using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// Who is in a course and how they get there: added by a teacher from a searchable list, with the course's code
/// (straight away or after approval) or, in an open or public course, by joining. Rights come from <see cref="CourseRights"/>.
/// </summary>
public interface ICourseMembershipService
{
    /// <summary>The members for the course's teachers and administrators; classmates do not see the list.</summary>
    Task<ServiceResult<CourseMembersView>> GetMembersAsync(int courseId, ResourceViewer viewer);

    /// <summary>
    /// Users who can be added, searched by name or e-mail (at least two letters, so the whole user list is never
    /// shown). Leaves out the owner and the members; for <see cref="CourseRole.Teacher"/> only teacher accounts.
    /// </summary>
    Task<ServiceResult<PagedResult<CourseCandidate>>> FindCandidatesAsync(
        int courseId, string? text, CourseRole role, int page, ResourceViewer viewer);

    /// <summary>Adds active members; present ones are skipped. Returns how many were added.</summary>
    Task<ServiceResult<int>> AddMembersAsync(int courseId, IEnumerable<string> userIds, CourseRole role, ResourceViewer viewer);

    /// <summary>Removes a member (or refuses a pending request). Teachers remove students, the owner anyone.</summary>
    Task<ServiceResult> RemoveMemberAsync(int courseId, string userId, ResourceViewer viewer);

    /// <summary>Lets pending students in. Returns how many were approved.</summary>
    Task<ServiceResult<int>> ApproveAsync(int courseId, IEnumerable<string> userIds, ResourceViewer viewer);

    /// <summary>Gives the course a new code (the old one stops working) or turns the code off.</summary>
    Task<ServiceResult<string?>> SetCodeAsync(int courseId, bool enabled, ResourceViewer viewer);

    /// <summary>Whether students who enter the code wait for a teacher's approval.</summary>
    Task<ServiceResult> SetRequireApprovalAsync(int courseId, bool requireApproval, ResourceViewer viewer);

    /// <summary>Joins the course with the code, as a student (pending when the course asks for approval).</summary>
    Task<ServiceResult<CourseJoinResult>> JoinByCodeAsync(string? code, ResourceViewer viewer);

    /// <summary>Joins an open or public course without a code.</summary>
    Task<ServiceResult<CourseJoinResult>> JoinAsync(int courseId, ResourceViewer viewer);

    /// <summary>Leaves the course (or withdraws a pending request); the owner cannot leave.</summary>
    Task<ServiceResult> LeaveAsync(int courseId, ResourceViewer viewer);

    /// <summary>
    /// Gives the course to another teacher: administrators only. The previous owner, if the account still exists,
    /// stays as a teacher of the course.
    /// </summary>
    Task<ServiceResult> TransferAsync(int courseId, string newOwnerId, ResourceViewer viewer);
}
