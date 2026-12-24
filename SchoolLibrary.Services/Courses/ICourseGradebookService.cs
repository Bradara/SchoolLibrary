using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// The gradebook of a course: every student with the course's exams and assignments. Practice is not in it, because
/// a teacher does not see how a particular student practised. Class exams taken with a code are not in it either:
/// their students are a name and a number, not an account.
/// </summary>
public interface ICourseGradebookService
{
    /// <summary>For the course's teachers and administrators, also when the course is archived.</summary>
    Task<ServiceResult<CourseGradebook>> GetAsync(int courseId, ResourceViewer viewer);
}
