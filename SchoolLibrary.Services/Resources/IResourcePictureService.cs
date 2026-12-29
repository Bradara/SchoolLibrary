using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources.Pictures;

namespace SchoolLibrary.Services.Resources;

/// <summary>An opened picture of a resource: the stream (the caller closes it) and its type.</summary>
public record StoredResourcePicture(Stream Content, string ContentType);

/// <summary>
/// Resources without a picture whose site may give one: those nobody looks for now (old ones, and those looked up
/// without a result) and those that wait for the background job.
/// </summary>
public record MissingPictures(int NotQueued, int Waiting);

/// <summary>
/// The picture on the card of a resource: the one its teacher chose or the one found on its site (Wikipedia, PhET), or
/// else the cover of the uploaded file.
/// </summary>
public interface IResourcePictureService
{
    /// <summary>
    /// Makes the file the picture of the resource, in place of an earlier one. Only for who may edit the resource;
    /// PNG, JPEG or WebP (recognized from the bytes) of at most <see cref="Resource.MaxPictureBytes"/>.
    /// </summary>
    Task<ServiceResult<Resource>> SetAsync(
        int resourceId, UploadedFile? file, string userId, bool isAdministrator, CancellationToken cancellationToken = default);

    /// <summary>
    /// The same for a picture of the page of the resource, taken by the teacher's browser: a page of someone else is
    /// kept with its author and license. Invalid when the page may not be photographed.
    /// </summary>
    Task<ServiceResult<Resource>> SetPageShotAsync(
        int resourceId, UploadedFile? file, string userId, bool isAdministrator, CancellationToken cancellationToken = default);

    /// <summary>
    /// The resources without a picture whose page can be photographed, the lessons first. For the administration.
    /// </summary>
    Task<IReadOnlyList<PageWithoutPicture>> GetPagesWithoutPictureAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps a picture of the page for a resource of any teacher. For the administration: only fills a missing picture
    /// (Conflict when there is one already), never replaces what a teacher has chosen.
    /// </summary>
    Task<ServiceResult<Resource>> SetMissingPageShotAsync(
        int resourceId, UploadedFile? file, CancellationToken cancellationToken = default);

    /// <summary>Takes the chosen picture away: the card shows the cover or the drawing again.</summary>
    Task<ServiceResult<Resource>> RemoveAsync(
        int resourceId, string userId, bool isAdministrator, CancellationToken cancellationToken = default);

    /// <summary>Whether the site of the resource is one whose pictures may be taken (YouTube only with an API key).</summary>
    bool CanLookUp(Resource resource);

    /// <summary>
    /// Takes the picture from the site of the resource now, in place of the present one, with its author and license.
    /// Without a free picture there, or when the site does not answer, nothing changes (Invalid with the reason).
    /// </summary>
    Task<ServiceResult<Resource>> LookUpAsync(
        int resourceId, string userId, bool isAdministrator, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the pictures of at most <paramref name="max"/> resources that wait for one (new ones and those with a new
    /// address) and returns how many were looked up. Run in the background.
    /// </summary>
    Task<int> LookUpDueAsync(int max, CancellationToken cancellationToken = default);

    /// <summary>How many resources have no picture although one may be found on their site.</summary>
    Task<MissingPictures> CountMissingAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Leaves every resource without a picture whose site may give one to the background job
    /// (<see cref="LookUpDueAsync"/>) and returns how many were added to those that wait.
    /// </summary>
    Task<int> QueueMissingAsync(CancellationToken cancellationToken = default);

    /// <summary>The picture, or null when there is none or the viewer may not see the resource.</summary>
    Task<StoredResourcePicture?> OpenAsync(int resourceId, ResourceViewer viewer, CancellationToken cancellationToken = default);
}
