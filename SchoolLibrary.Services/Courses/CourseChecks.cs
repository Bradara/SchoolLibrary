using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>The shared check of the course services: who the viewer is and whether they may do something.</summary>
internal static class CourseChecks
{
    public const string CourseNotFound = "Курсът не е намерен.";
    public const string NoRights = "Нямате право да променяте този курс.";
    public const string Archived = "Курсът е архивиран и не може да се променя.";

    public static Task<CourseMember?> MembershipAsync(ApplicationDbContext context, int courseId, string? userId) =>
        userId == null
            ? Task.FromResult<CourseMember?>(null)
            : context.CourseMembers.AsNoTracking().FirstOrDefaultAsync(m => m.CourseId == courseId && m.UserId == userId);

    /// <summary>The group of an active member; null for everybody else.</summary>
    public static async Task<int?> GroupIdAsync(ApplicationDbContext context, int courseId, string? userId) =>
        await MembershipAsync(context, courseId, userId) is { Status: CourseMemberStatus.Active } member ? member.GroupId : null;

    public static async Task<CourseViewerRole> RoleAsync(ApplicationDbContext context, Course course, ResourceViewer viewer) =>
        CourseRights.RoleOf(course, viewer, await MembershipAsync(context, course.Id, viewer.UserId));

    /// <summary>
    /// Not found when the viewer does not see the course (it is not revealed), forbidden when the role may not
    /// do it, a conflict when only the archive is in the way.
    /// </summary>
    public static async Task<ServiceResult<T>> CheckAsync<T>(
        ApplicationDbContext context, Course course, ResourceViewer viewer, Func<CourseViewerRole, bool> allowed,
        bool allowArchived, T value)
    {
        var role = await RoleAsync(context, course, viewer);
        if (!CourseRights.CanSeeCourse(role))
        {
            return ServiceResult<T>.Failure(ServiceError.NotFound, CourseNotFound);
        }

        if (!allowed(role))
        {
            return ServiceResult<T>.Failure(ServiceError.Forbidden, NoRights);
        }

        return !allowArchived && course.ArchivedOn != null
            ? ServiceResult<T>.Failure(ServiceError.Conflict, Archived)
            : ServiceResult<T>.Success(value);
    }
}
