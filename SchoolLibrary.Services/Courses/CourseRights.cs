using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>Who the viewer is for one course. The order matters only for reading; the rules are in <see cref="CourseRights"/>.</summary>
public enum CourseViewerRole
{
    /// <summary>Does not see the course at all (a private course, a hidden one, or a guest at a non-public one).</summary>
    None,

    /// <summary>Not signed in, at a public course: reads the content.</summary>
    Guest,

    /// <summary>Signed in but not a member of an open or public course: sees the course and can join.</summary>
    Visitor,

    /// <summary>Joined with the code and waits for the teacher's approval.</summary>
    Pending,

    Student,

    /// <summary>A teacher the owner added: edits the content and the members.</summary>
    Teacher,

    /// <summary>The teacher who created the course.</summary>
    Owner,

    /// <summary>Sees every course and every item; does not edit the content (like resources).</summary>
    Administrator,

    /// <summary>An administrator whom the owner added as a teacher: edits like a teacher, keeps the administrator's rights.</summary>
    TeacherAdministrator
}

/// <summary>
/// The rules of who sees and edits a course, in one place. Every page and service asks here, so a private
/// course is hidden the same way everywhere.
/// </summary>
public static class CourseRights
{
    /// <summary>
    /// The viewer's role in the course. <paramref name="membership"/> is the viewer's own member row, if any.
    /// A course hidden by an administrator is seen only by its teachers and administrators. The place in the course
    /// comes before the administrator role: an administrator who also teaches edits their own courses.
    /// </summary>
    public static CourseViewerRole RoleOf(Course course, ResourceViewer viewer, CourseMember? membership)
    {
        var userId = viewer.UserId;
        if (userId != null && course.OwnerId == userId)
        {
            return CourseViewerRole.Owner;
        }

        var member = membership != null && membership.UserId == userId && membership.CourseId == course.Id ? membership : null;
        if (member is { Role: CourseRole.Teacher })
        {
            return viewer.IsAdministrator ? CourseViewerRole.TeacherAdministrator : CourseViewerRole.Teacher;
        }

        if (viewer.IsAdministrator)
        {
            return CourseViewerRole.Administrator;
        }

        if (course.IsHiddenByAdmin)
        {
            return CourseViewerRole.None;
        }

        if (member != null)
        {
            return member.Status == CourseMemberStatus.Active ? CourseViewerRole.Student : CourseViewerRole.Pending;
        }

        return course.Access switch
        {
            CourseAccess.Public => userId == null ? CourseViewerRole.Guest : CourseViewerRole.Visitor,
            CourseAccess.Open => userId == null ? CourseViewerRole.None : CourseViewerRole.Visitor,
            _ => CourseViewerRole.None
        };
    }

    /// <summary>Whether the viewer sees the course at all (its page, title and description).</summary>
    public static bool CanSeeCourse(CourseViewerRole role) => role != CourseViewerRole.None;

    /// <summary>
    /// Whether the viewer sees the topics and items (only the visible ones, unless <see cref="SeesHidden"/>).
    /// In an open course a visitor sees only the description until joining; in a public course everyone reads.
    /// </summary>
    public static bool CanSeeContent(Course course, CourseViewerRole role) => role switch
    {
        CourseViewerRole.Student or CourseViewerRole.Teacher or CourseViewerRole.Owner
            or CourseViewerRole.Administrator or CourseViewerRole.TeacherAdministrator => true,
        CourseViewerRole.Guest or CourseViewerRole.Visitor or CourseViewerRole.Pending => course.Access == CourseAccess.Public,
        _ => false
    };

    /// <summary>Whether the viewer sees hidden topics and items (they plan the course).</summary>
    public static bool SeesHidden(CourseViewerRole role) =>
        EditsContent(role) || role == CourseViewerRole.Administrator;

    /// <summary>Whether the role edits topics and items (an administrator does not edit, like resources).</summary>
    public static bool EditsContent(CourseViewerRole role) =>
        role is CourseViewerRole.Teacher or CourseViewerRole.TeacherAdministrator or CourseViewerRole.Owner;

    /// <summary>Whether the role changes the settings (name, access, license, subjects): only the owner.</summary>
    public static bool EditsSettings(CourseViewerRole role) => role == CourseViewerRole.Owner;

    /// <summary>Whether the viewer edits topics and items now; an archived course is read-only.</summary>
    public static bool CanEditContent(Course course, CourseViewerRole role) => course.ArchivedOn == null && EditsContent(role);

    /// <summary>Whether the viewer changes the settings now; an archived course is read-only.</summary>
    public static bool CanEditSettings(Course course, CourseViewerRole role) => course.ArchivedOn == null && EditsSettings(role);

    /// <summary>Whether the viewer sees the member list: the course's teachers and administrators, not the classmates.</summary>
    public static bool SeesMembers(CourseViewerRole role) => SeesHidden(role);

    /// <summary>Whether the role adds, approves and removes students and changes the code: the course's teachers.</summary>
    public static bool ManagesStudents(CourseViewerRole role) => EditsContent(role);

    /// <summary>Whether the role adds and removes teachers: only the owner.</summary>
    public static bool ManagesTeachers(CourseViewerRole role) => role == CourseViewerRole.Owner;

    /// <summary>Whether the viewer archives, restores or deletes the course: the owner or an administrator.</summary>
    public static bool CanManage(CourseViewerRole role) =>
        role is CourseViewerRole.Owner or CourseViewerRole.Administrator or CourseViewerRole.TeacherAdministrator;

    /// <summary>Whether a signed-in visitor can join the course without a code (open and public courses).</summary>
    public static bool CanJoinFreely(Course course, CourseViewerRole role) =>
        role == CourseViewerRole.Visitor && course.ArchivedOn == null && course.Access != CourseAccess.Private;

    /// <summary>
    /// Whether the viewer may make a course of their own from this one. Only teachers have courses. The course's
    /// teachers may always, also from an archived course; another teacher only while the course is public and its
    /// license (it must be loaded) allows copying.
    /// </summary>
    public static bool CanCopy(Course course, CourseViewerRole role, ResourceViewer viewer) =>
        IsTeacher(viewer)
        && (EditsContent(role)
            || (CanSeeCourse(role) && course is { Access: CourseAccess.Public, IsHiddenByAdmin: false, License.AllowsCopying: true }));

    /// <summary>Whether the viewer's account is a teacher's (an administrator may be a teacher too).</summary>
    public static bool IsTeacher(ResourceViewer viewer) =>
        viewer.UserId != null && viewer.Audience.HasFlag(ResourceAudience.Teachers);

    /// <summary>
    /// The courses the viewer sees at all, in SQL. Mirrors <see cref="RoleOf"/> + <see cref="CanSeeCourse"/>:
    /// owners and teacher members always, other members and visitors only while the course is not hidden.
    /// </summary>
    public static IQueryable<Course> VisibleTo(this IQueryable<Course> query, ResourceViewer viewer)
    {
        if (viewer.IsAdministrator)
        {
            return query;
        }

        var userId = viewer.UserId;
        if (userId == null)
        {
            return query.Where(c => !c.IsHiddenByAdmin && c.Access == CourseAccess.Public);
        }

        return query.Where(c =>
            c.OwnerId == userId
            || c.Members.Any(m => m.UserId == userId && m.Role == CourseRole.Teacher)
            || (!c.IsHiddenByAdmin && (c.Access != CourseAccess.Private || c.Members.Any(m => m.UserId == userId))));
    }
}
