using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Resources;

/// <summary>An opened picture of a resource: the stream (the caller closes it) and its type.</summary>
public record StoredResourcePicture(Stream Content, string ContentType);

/// <summary>
/// The picture on the card of a resource: the one its teacher chose, or else the cover of the uploaded file.
/// </summary>
public interface IResourcePictureService
{
    /// <summary>
    /// Makes the file the picture of the resource, in place of an earlier one. Only for who may edit the resource;
    /// PNG, JPEG or WebP (recognized from the bytes) of at most <see cref="Resource.MaxPictureBytes"/>.
    /// </summary>
    Task<ServiceResult<Resource>> SetAsync(
        int resourceId, UploadedFile? file, string userId, bool isAdministrator, CancellationToken cancellationToken = default);

    /// <summary>Takes the chosen picture away: the card shows the cover or the drawing again.</summary>
    Task<ServiceResult<Resource>> RemoveAsync(
        int resourceId, string userId, bool isAdministrator, CancellationToken cancellationToken = default);

    /// <summary>The picture, or null when there is none or the viewer may not see the resource.</summary>
    Task<StoredResourcePicture?> OpenAsync(int resourceId, ResourceViewer viewer, CancellationToken cancellationToken = default);
}
