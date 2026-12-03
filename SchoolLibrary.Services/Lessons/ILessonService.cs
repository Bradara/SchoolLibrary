using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Lessons;

/// <summary>
/// The steps of a lesson: free resources, uploaded materials, practice quizzes and class exams that the
/// lesson's teacher adds and orders. Only the person who may edit the lesson changes its steps.
/// </summary>
public interface ILessonService
{
    /// <summary>
    /// The lesson and the steps the viewer may see. Null when the resource is not a lesson or the viewer
    /// may not see it. The teacher also sees hidden and unavailable steps, marked as such.
    /// </summary>
    Task<LessonPath?> GetPathAsync(int lessonId, ResourceViewer viewer);

    /// <summary>Items of one picker tab, newest first, with those already in the lesson marked.</summary>
    Task<ServiceResult<PagedResult<LessonCandidate>>> GetCandidatesAsync(
        int lessonId, ResourceViewer viewer, LessonCandidateSource source, string? search, bool sameSubject, int page, int pageSize = LessonService.DefaultPageSize);

    /// <summary>Adds the items at the end of the lesson; items already in it are skipped. Returns how many were added.</summary>
    Task<ServiceResult<int>> AddAsync(int lessonId, ResourceViewer viewer, IEnumerable<LessonTarget> targets);

    /// <summary>Removes a step and renumbers the rest.</summary>
    Task<ServiceResult> RemoveAsync(int itemId, ResourceViewer viewer);

    /// <summary>Moves a step one place up (negative) or down (positive).</summary>
    Task<ServiceResult> MoveAsync(int itemId, ResourceViewer viewer, int direction);

    /// <summary>Sets the teacher's short instruction for a step; empty removes it.</summary>
    Task<ServiceResult> SetNoteAsync(int itemId, ResourceViewer viewer, string? note);
}
