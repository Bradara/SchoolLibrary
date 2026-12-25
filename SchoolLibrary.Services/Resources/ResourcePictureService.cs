using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Resources;

/// <inheritdoc />
public class ResourcePictureService : IResourcePictureService
{
    public const string KeyPrefix = "pictures/";

    private const string NoFileMessage = "Изберете картинка.";
    private const string NotAllowedMessage = "Разрешени са само картинки PNG, JPEG и WebP.";
    private const string TooLargeMessage = "Картинката е по-голяма от 2 МБ.";

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;

    public ResourcePictureService(ApplicationDbContext context, IFileStorage storage)
    {
        _context = context;
        _storage = storage;
    }

    public async Task<ServiceResult<Resource>> SetAsync(
        int resourceId, UploadedFile? file, string userId, bool isAdministrator, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(resourceId, userId, isAdministrator, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        if (file == null || file.Length <= 0)
        {
            return Invalid(NoFileMessage);
        }

        if (file.Length > Resource.MaxPictureBytes)
        {
            return Invalid(TooLargeMessage);
        }

        // The declared length may be wrong: read at most one byte over the limit
        var buffer = new byte[Resource.MaxPictureBytes + 1];
        var length = await file.Content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
        if (length is 0 or > Resource.MaxPictureBytes)
        {
            return Invalid(length == 0 ? NoFileMessage : TooLargeMessage);
        }

        // From the bytes, never from the name; no GIF, which could blink among the cards
        if (QuestionImageFiles.DetectType(buffer.AsSpan(0, length).ToArray()) is not { ContentType: not "image/gif" } type)
        {
            return Invalid(NotAllowedMessage);
        }

        var resource = loaded.Value!;
        var oldKey = resource.PictureKey;
        var key = $"{KeyPrefix}{Guid.NewGuid():N}{type.Extension}";
        await _storage.SaveAsync(key, new MemoryStream(buffer, 0, length, writable: false), cancellationToken);

        try
        {
            resource.PictureKey = key;
            resource.PictureContentType = type.ContentType;
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // The row still points to the old picture: the new one would be an orphan
            await _storage.DeleteAsync(key, CancellationToken.None);
            throw;
        }

        if (oldKey != null)
        {
            await _storage.DeleteAsync(oldKey, CancellationToken.None);
        }

        return loaded;
    }

    public async Task<ServiceResult<Resource>> RemoveAsync(
        int resourceId, string userId, bool isAdministrator, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(resourceId, userId, isAdministrator, cancellationToken);
        if (loaded.Value is not { PictureKey: { } key } resource)
        {
            return loaded;
        }

        resource.PictureKey = null;
        resource.PictureContentType = null;
        await _context.SaveChangesAsync(cancellationToken);
        await _storage.DeleteAsync(key, CancellationToken.None);
        return loaded;
    }

    public async Task<StoredResourcePicture?> OpenAsync(
        int resourceId, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        var picture = await _context.Resources.AsNoTracking().VisibleTo(viewer)
            .Where(r => r.Id == resourceId)
            .Select(r => new
            {
                r.PictureKey,
                r.PictureContentType,
                CoverKey = r.File == null ? null : r.File.CoverKey,
                CoverContentType = r.File == null ? null : r.File.CoverContentType
            })
            .FirstOrDefaultAsync(cancellationToken);

        var (key, type) = picture?.PictureKey != null
            ? (picture.PictureKey, picture.PictureContentType)
            : (picture?.CoverKey, picture?.CoverContentType);
        if (key == null || type == null)
        {
            return null;
        }

        var content = await _storage.OpenReadAsync(key, cancellationToken);
        return content == null ? null : new StoredResourcePicture(content, type);
    }

    private async Task<ServiceResult<Resource>> LoadAsync(
        int resourceId, string userId, bool isAdministrator, CancellationToken cancellationToken)
    {
        var resource = await _context.Resources.FirstOrDefaultAsync(r => r.Id == resourceId, cancellationToken);
        if (resource == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, "Ресурсът не е намерен.");
        }

        return ResourcePermissions.CanEdit(resource, userId, isAdministrator)
            ? ServiceResult<Resource>.Success(resource)
            : ServiceResult<Resource>.Failure(ServiceError.Forbidden, "Нямате право да променяте този ресурс.");
    }

    private static ServiceResult<Resource> Invalid(string message) =>
        ServiceResult<Resource>.Failure(ServiceError.Invalid, message);
}
