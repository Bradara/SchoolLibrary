using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Resources;

/// <summary>
/// Cover pictures of uploaded files, kept in the file storage. An EPUB book carries its cover inside; a PDF and a
/// Markdown document have none, so the browser draws the first page or the beginning of the text and sends the
/// picture, which is checked here.
/// </summary>
public static class ResourceCovers
{
    public const string KeyPrefix = "covers/";

    /// <summary>The largest drawn picture that is accepted (the browser sends about 30–80 KB).</summary>
    public const int MaxDrawnCoverBytes = 300 * 1024;

    /// <summary>
    /// The version of the resource's picture for its address (the file id from the storage key): the picture the
    /// teacher chose, or else the cover of the file; null without both. A new picture gets a new address, so browsers
    /// may keep it for long.
    /// </summary>
    public static string? VersionOf(Resource resource) =>
        Path.GetFileNameWithoutExtension(resource.PictureKey ?? resource.File?.CoverKey);

    /// <summary>Whether the uploaded file is an EPUB book, which has its cover inside.</summary>
    public static bool IsBook(ResourceFile file) => file.ContentType == EpubLocation.EpubContentType;

    /// <summary>Whether the uploaded file is a PDF or a Markdown document, whose cover is drawn by the browser.</summary>
    public static bool IsDrawn(ResourceFile file) =>
        file.ContentType == PdfLocation.PdfContentType || MarkdownLocation.IsMarkdown(file.ContentType);

    /// <summary>
    /// The type of a drawn picture: PNG, JPEG or WebP recognized from the bytes, at most
    /// <see cref="MaxDrawnCoverBytes"/>. Anything else (GIF, SVG, HTML, an empty or too large file) gives null.
    /// </summary>
    public static (string ContentType, string Extension)? DrawnCoverType(byte[]? picture)
    {
        if (picture == null || picture.Length == 0 || picture.Length > MaxDrawnCoverBytes)
        {
            return null;
        }

        var type = QuestionImageFiles.DetectType(picture);
        return type is { ContentType: not "image/gif" } ? type : null;
    }

    /// <summary>
    /// Stores the drawn picture of a PDF or a Markdown document and records it on <paramref name="file"/>. Returns the new key, or
    /// null when the picture is not accepted (nothing is stored then). As with a book, the caller saves the row
    /// and deletes the key again if that fails.
    /// </summary>
    public static async Task<string?> AttachDrawnCoverAsync(
        ResourceFile file, byte[]? picture, IFileStorage storage, CancellationToken cancellationToken = default)
    {
        if (!IsDrawn(file) || DrawnCoverType(picture) is not { } type)
        {
            return null;
        }

        var key = $"{KeyPrefix}{Guid.NewGuid():N}{type.Extension}";
        await storage.SaveAsync(key, new MemoryStream(picture!, writable: false), cancellationToken);
        file.CoverKey = key;
        file.CoverContentType = type.ContentType;
        return key;
    }

    /// <summary>
    /// Stores the cover of the book and records it on <paramref name="file"/>. Returns the new key, or null when
    /// the book has no usable cover (nothing is stored then). The caller saves the database row and deletes the
    /// key again if that fails.
    /// </summary>
    public static async Task<string?> AttachAsync(
        ResourceFile file, byte[] epub, IFileStorage storage, CancellationToken cancellationToken = default)
    {
        var cover = EpubMetadata.Read(epub).Cover;
        if (cover == null)
        {
            return null;
        }

        var key = $"{KeyPrefix}{Guid.NewGuid():N}{cover.Extension}";
        await storage.SaveAsync(key, new MemoryStream(cover.Bytes, writable: false), cancellationToken);
        file.CoverKey = key;
        file.CoverContentType = cover.ContentType;
        return key;
    }
}
