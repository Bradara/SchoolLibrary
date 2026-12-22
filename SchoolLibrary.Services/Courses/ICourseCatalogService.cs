using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// The course list: scopes, search, subjects and grades. Every number counts only the courses the viewer sees,
/// so a private course never shows through a count.
/// </summary>
public interface ICourseCatalogService
{
    Task<PagedResult<CourseListItem>> SearchAsync(CourseFilter filter, ResourceViewer viewer);

    /// <summary>The subjects of the courses with their numbers (the filter without its subject); "Без предмет" last.</summary>
    Task<IReadOnlyList<SubjectFacet>> GetSubjectFacetsAsync(CourseFilter filter, ResourceViewer viewer);

    /// <summary>How many courses each scope would show with the same search, subject and grade.</summary>
    Task<CourseScopeCounts> GetScopeCountsAsync(CourseFilter filter, ResourceViewer viewer);
}
