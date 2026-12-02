using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Resources;

/// <summary>Pictures put into Markdown documents written in the site's editor.</summary>
public interface IDocumentImageService
{
    /// <summary>
    /// Stores a picture uploaded by a teacher: PNG, JPEG, GIF or WebP recognized from the bytes (never SVG),
    /// at most 2 MB, at most <see cref="DocumentImage.MaxPerUserPerDay"/> in 24 hours per teacher. The guid
    /// in the storage key (<see cref="DocumentImageService.FileIdOf"/>) is the picture's address.
    /// </summary>
    Task<ServiceResult<DocumentImage>> UploadAsync(UploadedFile file, string userId, CancellationToken cancellationToken = default);

    /// <summary>The bytes of a picture by the id of its stored file; null when there is none.</summary>
    Task<StoredDocumentImage?> OpenAsync(Guid fileId, CancellationToken cancellationToken = default);
}

/// <summary>A picture opened for sending to the browser.</summary>
public sealed record StoredDocumentImage(Stream Content, string ContentType);
