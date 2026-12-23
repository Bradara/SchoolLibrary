using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Assignments;

/// <summary>
/// The student's side of an assignment: a draft kept on the server, then handing it in. A new draft starts as a
/// copy of the last work, which stays handed in until the draft takes its place. An assignment the viewer may not
/// read is reported as not found; its teachers and administrators do not hand in (forbidden).
/// </summary>
public interface ISubmissionService
{
    Task<ServiceResult<StudentAssignmentView>> GetAsync(int assignmentId, ResourceViewer viewer);

    /// <summary>
    /// The student's own state in each of the assignments they started. The course page asks for the assignments it
    /// already shows, so the right to read them is not checked again.
    /// </summary>
    Task<IReadOnlyDictionary<int, SubmissionState>> GetStatesAsync(string userId, IReadOnlyCollection<int> assignmentIds);

    /// <summary>
    /// Starts a draft from the last work (to replace it before the deadline, or to correct returned work); does
    /// nothing when there is a draft already.
    /// </summary>
    Task<ServiceResult> StartAsync(int assignmentId, ResourceViewer viewer);

    /// <summary>Saves the text of the draft, starting one when needed. Returns when it was saved (UTC).</summary>
    Task<ServiceResult<DateTime>> SaveTextAsync(int assignmentId, string? text, ResourceViewer viewer);

    /// <summary>
    /// Adds a PDF or a photo (recognized from the bytes) to the draft, starting one when needed. Returns the file's id.
    /// </summary>
    Task<ServiceResult<int>> AddFileAsync(int assignmentId, UploadedFile? file, ResourceViewer viewer, CancellationToken cancellationToken = default);

    /// <summary>Removes a file from the viewer's own draft.</summary>
    Task<ServiceResult> RemoveFileAsync(int fileId, ResourceViewer viewer);

    /// <summary>Throws the draft away; what was handed in stays.</summary>
    Task<ServiceResult> DiscardDraftAsync(int assignmentId, ResourceViewer viewer);

    /// <summary>
    /// Hands in the draft, with <paramref name="text"/> as its text unless it is null. Takes the place of work the
    /// teacher has not looked at yet; after returned work it is the next try.
    /// </summary>
    Task<ServiceResult> SubmitAsync(int assignmentId, string? text, ResourceViewer viewer);

    /// <summary>
    /// Opens a file: the student's own always; handed-in work also for the course's teachers and administrators.
    /// Not found for everyone else.
    /// </summary>
    Task<ServiceResult<AssignmentDownload>> OpenFileAsync(int fileId, ResourceViewer viewer, CancellationToken cancellationToken = default);
}
