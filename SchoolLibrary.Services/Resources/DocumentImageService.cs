using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Resources;

/// <inheritdoc />
public class DocumentImageService : IDocumentImageService
{
    public const string KeyPrefix = "documents/";

    private const string NoFileMessage = "Изберете изображение.";
    private const string NotAllowedMessage = "Разрешени са само изображения PNG, JPEG, GIF и WebP.";
    private const string TooLargeMessage = "Изображението е по-голямо от 2 МБ.";
    private const string TooManyMessage = "През последните 24 часа сте качили 100 изображения — това е най-много. Опитайте по-късно.";

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;
    private readonly TimeProvider _time;

    public DocumentImageService(ApplicationDbContext context, IFileStorage storage, TimeProvider? time = null)
    {
        _context = context;
        _storage = storage;
        _time = time ?? TimeProvider.System;
    }

    public async Task<ServiceResult<DocumentImage>> UploadAsync(
        UploadedFile file, string userId, CancellationToken cancellationToken = default)
    {
        if (file == null || file.Length <= 0)
        {
            return Invalid(NoFileMessage);
        }

        if (file.Length > DocumentImage.MaxSizeBytes)
        {
            return Invalid(TooLargeMessage);
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var since = now.AddDays(-1);
        var today = await _context.DocumentImages
            .CountAsync(i => i.OwnerId == userId && i.UploadedOn > since, cancellationToken);
        if (today >= DocumentImage.MaxPerUserPerDay)
        {
            return Invalid(TooManyMessage);
        }

        // The declared length may be wrong: read at most one byte over the limit
        var bytes = await ReadLimitedAsync(file.Content, DocumentImage.MaxSizeBytes + 1, cancellationToken);
        if (bytes.Length == 0)
        {
            return Invalid(NoFileMessage);
        }

        if (bytes.Length > DocumentImage.MaxSizeBytes)
        {
            return Invalid(TooLargeMessage);
        }

        // The same check as for question pictures: the type comes from the bytes, never from the name
        var type = QuestionImageFiles.DetectType(bytes);
        if (type == null)
        {
            return Invalid(NotAllowedMessage);
        }

        var key = $"{KeyPrefix}{Guid.NewGuid():N}{type.Value.Extension}";
        await _storage.SaveAsync(key, new MemoryStream(bytes, writable: false), cancellationToken);

        try
        {
            var image = new DocumentImage
            {
                StorageKey = key,
                FileName = QuestionImageFiles.CleanFileName(file.FileName, type.Value.Extension),
                ContentType = type.Value.ContentType,
                SizeBytes = bytes.Length,
                OwnerId = userId,
                UploadedOn = now
            };

            _context.DocumentImages.Add(image);
            await _context.SaveChangesAsync(cancellationToken);
            return ServiceResult<DocumentImage>.Success(image);
        }
        catch
        {
            // Never leave an orphan file behind when the database write fails
            await _storage.DeleteAsync(key, cancellationToken);
            throw;
        }
    }

    public async Task<StoredDocumentImage?> OpenAsync(Guid fileId, CancellationToken cancellationToken = default)
    {
        // Every key made for a picture is "documents/{guid}{extension}"
        var prefix = $"{KeyPrefix}{fileId:N}.";
        var image = await _context.DocumentImages
            .AsNoTracking()
            .Where(i => i.StorageKey.StartsWith(prefix))
            .Select(i => new { i.StorageKey, i.ContentType })
            .FirstOrDefaultAsync(cancellationToken);
        if (image == null)
        {
            return null;
        }

        var content = await _storage.OpenReadAsync(image.StorageKey, cancellationToken);
        return content == null ? null : new StoredDocumentImage(content, image.ContentType);
    }

    /// <summary>The file id in a key made by this service, or null for another key.</summary>
    public static Guid? FileIdOf(string storageKey)
    {
        if (!storageKey.StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var name = Path.GetFileNameWithoutExtension(storageKey[KeyPrefix.Length..]);
        return Guid.TryParseExact(name, "N", out var id) ? id : null;
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream content, int limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while (buffer.Length < limit
               && (read = await content.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, limit - buffer.Length)), cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static ServiceResult<DocumentImage> Invalid(string message)
        => ServiceResult<DocumentImage>.Failure(ServiceError.Invalid, message);
}
