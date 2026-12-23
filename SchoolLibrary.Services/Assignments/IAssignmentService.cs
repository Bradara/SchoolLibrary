using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Assignments;

/// <summary>
/// Assignments of a course: its teachers make, change and delete them. A course the viewer may not see is reported
/// as not found; an archived one refuses every change.
/// </summary>
public interface IAssignmentService
{
    /// <summary>The assignment for the course's teachers and administrators.</summary>
    Task<ServiceResult<AssignmentView>> GetAsync(int id, ResourceViewer viewer);

    /// <summary>Makes an open assignment at the end of a course topic. Returns its id.</summary>
    Task<ServiceResult<int>> CreateAsync(int topicId, AssignmentInput input, ResourceViewer viewer);

    /// <summary>
    /// Changes the assignment. A moved deadline is applied to the work already handed in; the maximum cannot go
    /// below points already given.
    /// </summary>
    Task<ServiceResult> UpdateAsync(int id, AssignmentInput input, ResourceViewer viewer);

    /// <summary>Lets the students hand in, or stops them.</summary>
    Task<ServiceResult> SetOpenAsync(int id, bool open, ResourceViewer viewer);

    /// <summary>
    /// Deletes the assignment with its files, its place in the topic and the students' drafts; a conflict once
    /// work was handed in.
    /// </summary>
    Task<ServiceResult> DeleteAsync(int id, ResourceViewer viewer);

    /// <summary>Attaches a PDF (recognized from its bytes). Returns the file's id.</summary>
    Task<ServiceResult<int>> AddFileAsync(int id, UploadedFile? file, ResourceViewer viewer, CancellationToken cancellationToken = default);

    Task<ServiceResult> RemoveFileAsync(int fileId, ResourceViewer viewer);

    /// <summary>Opens an attached file for whoever may read the assignment; not found for everyone else.</summary>
    Task<ServiceResult<AssignmentDownload>> OpenFileAsync(int fileId, ResourceViewer viewer, CancellationToken cancellationToken = default);
}
