using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Resources;

/// <summary>What happened to the books looked at by <see cref="IResourceCoverService.ExtractMissingAsync"/>.</summary>
/// <param name="Checked">Books without a cover that were looked at.</param>
/// <param name="Added">Books that got a cover.</param>
/// <param name="WithoutCover">Books with no usable cover picture inside.</param>
/// <param name="FileMissing">Books whose file is not in the storage (or is larger than any upload may be).</param>
public record CoverExtractionResult(int Checked, int Added, int WithoutCover, int FileMissing);

/// <summary>A PDF or a Markdown document without a cover, for the administrator's browser to draw one.</summary>
/// <param name="ResourceId">The uploaded resource.</param>
/// <param name="Title">Its title, shown while the covers are made.</param>
/// <param name="IsMarkdown">A Markdown document (the beginning of its text is drawn), not a PDF (its first page).</param>
public record DocumentWithoutCover(int ResourceId, string Title, bool IsMarkdown);

/// <summary>Covers for books, PDF files and Markdown documents uploaded before covers were kept.</summary>
public interface IResourceCoverService
{
    /// <summary>How many uploaded EPUB books have no cover yet.</summary>
    Task<int> CountBooksWithoutCoverAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the cover out of every uploaded EPUB that has none and stores it. Each book is saved on its own, so the
    /// books done before a failure keep their covers.
    /// </summary>
    Task<CoverExtractionResult> ExtractMissingAsync(CancellationToken cancellationToken = default);

    /// <summary>How many uploaded PDF files and Markdown documents have no cover yet.</summary>
    Task<int> CountDocumentsWithoutCoverAsync(CancellationToken cancellationToken = default);

    /// <summary>The uploaded PDF files and Markdown documents without a cover, oldest first.</summary>
    Task<IReadOnlyList<DocumentWithoutCover>> GetDocumentsWithoutCoverAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores what the administrator's browser has drawn as the cover. Refused when the resource is not an
    /// uploaded PDF or Markdown document (NotFound), already has a cover (Conflict) or the picture is not a PNG,
    /// JPEG or WebP of at most <see cref="ResourceCovers.MaxDrawnCoverBytes"/> (Invalid).
    /// </summary>
    Task<ServiceResult> SetDrawnCoverAsync(int resourceId, byte[]? picture, CancellationToken cancellationToken = default);
}
