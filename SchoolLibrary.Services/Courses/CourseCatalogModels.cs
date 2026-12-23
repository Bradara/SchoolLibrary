using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Courses;

/// <summary>Which courses the list shows.</summary>
public enum CourseScope
{
    /// <summary>The courses the viewer owns or is in (also waiting for approval); not the archived ones.</summary>
    Mine,

    /// <summary>Open and public courses the viewer sees; for a guest only the public ones.</summary>
    Shared,

    /// <summary>Every course that is not archived: administrators only (others get <see cref="Mine"/>).</summary>
    All,

    /// <summary>Archived courses the viewer owns or was in; administrators see every archived course.</summary>
    Archive
}

/// <summary>How the list is ordered.</summary>
public enum CourseSort
{
    Newest,
    Title
}

/// <summary>The choices on the course list. <see cref="NoSubject"/> as the subject means courses without one.</summary>
public record CourseFilter(
    CourseScope Scope = CourseScope.Shared,
    string? Search = null,
    int? CategoryId = null,
    int? GradeLevelId = null,
    CourseSort Sort = CourseSort.Newest,
    int Page = 1,
    int PageSize = CourseFilter.DefaultPageSize)
{
    /// <summary>12 cards fill rows of 4, 3, 2 and 1 columns, like the catalog.</summary>
    public const int DefaultPageSize = 12;

    public const int MaxPageSize = 50;
    public const int MaxSearchLength = 100;
    public const int NoSubject = 0;
    public const string NoSubjectName = "Без предмет";
}

/// <summary>A course on the list, with the viewer's place in it.</summary>
public record CourseListItem(
    int Id,
    string Title,
    string? Description,
    CourseAccess Access,
    string? OwnerName,
    IReadOnlyList<Category> Subjects,
    IReadOnlyList<GradeLevel> Grades,
    int TopicCount,
    CourseViewerRole Role,
    bool IsArchived,
    bool IsHiddenByAdmin,
    DateTime CreatedOn)
{
    /// <summary>The viewer is in the course (also as a teacher or waiting).</summary>
    public bool IsMember => Role is CourseViewerRole.Student or CourseViewerRole.Pending
        or CourseViewerRole.Teacher or CourseViewerRole.TeacherAdministrator or CourseViewerRole.Owner;
}

/// <summary>How many courses each scope would show with the other choices, for the switch above the list.</summary>
public record CourseScopeCounts(int Mine, int Shared, int All, int Archive)
{
    public int Of(CourseScope scope) => scope switch
    {
        CourseScope.Mine => Mine,
        CourseScope.Shared => Shared,
        CourseScope.All => All,
        _ => Archive
    };
}
