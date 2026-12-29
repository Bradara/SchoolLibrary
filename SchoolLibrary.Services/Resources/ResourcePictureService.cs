using System.Net.Http;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources.Pictures;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Resources;

/// <inheritdoc />
public class ResourcePictureService : IResourcePictureService
{
    public const string KeyPrefix = "pictures/";

    private const string NoFileMessage = "Изберете картинка.";
    private const string NotAllowedMessage = "Разрешени са само картинки PNG, JPEG и WebP.";
    private const string TooLargeMessage = "Картинката е по-голяма от 2 МБ.";

    /// <summary>When a site does not answer, a new resource is tried again after this long...</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>...until it is this old.</summary>
    public static readonly TimeSpan RetryUntil = TimeSpan.FromDays(2);

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;
    private readonly IReadOnlyList<IResourcePictureSource> _sources;

    public ResourcePictureService(ApplicationDbContext context, IFileStorage storage, IEnumerable<IResourcePictureSource> sources)
    {
        _sources = sources.ToList();
        _context = context;
        _storage = storage;
    }

    public async Task<ServiceResult<Resource>> SetAsync(
        int resourceId, UploadedFile? file, string userId, bool isAdministrator, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(resourceId, userId, isAdministrator, cancellationToken);
        return loaded.Succeeded ? await StoreFileAsync(loaded, file, credit: null, cancellationToken) : loaded;
    }

    public async Task<ServiceResult<Resource>> SetPageShotAsync(
        int resourceId, UploadedFile? file, string userId, bool isAdministrator, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(resourceId, userId, isAdministrator, cancellationToken);
        return loaded.Succeeded ? await StorePageShotAsync(loaded, file, cancellationToken) : loaded;
    }

    public async Task<IReadOnlyList<PageWithoutPicture>> GetPagesWithoutPictureAsync(CancellationToken cancellationToken = default)
    {
        // Those in the queue of the background job may still get the picture of their site
        var resources = await _context.Resources.AsNoTracking()
            .Where(r => r.PictureKey == null && r.PictureLookupOn == null && r.Kind != ResourceKind.Upload && r.Url != "")
            .OrderBy(r => r.Kind).ThenBy(r => r.Title).ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

        return resources
            .Select(r => (Resource: r, Page: ResourcePageShots.PageOf(r)))
            .Where(r => r.Page != null)
            .Select(r => new PageWithoutPicture(r.Resource.Id, r.Resource.Title, r.Page!))
            .ToList();
    }

    public async Task<ServiceResult<Resource>> SetMissingPageShotAsync(
        int resourceId, UploadedFile? file, CancellationToken cancellationToken = default)
    {
        var resource = await _context.Resources.FirstOrDefaultAsync(r => r.Id == resourceId, cancellationToken);
        if (resource == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, "Ресурсът не е намерен.");
        }

        return resource.PictureKey != null
            ? ServiceResult<Resource>.Failure(ServiceError.Conflict, "Ресурсът вече има картинка.")
            : await StorePageShotAsync(ServiceResult<Resource>.Success(resource), file, cancellationToken);
    }

    private async Task<ServiceResult<Resource>> StorePageShotAsync(
        ServiceResult<Resource> loaded, UploadedFile? file, CancellationToken cancellationToken)
    {
        var resource = loaded.Value!;
        if (ResourcePageShots.PageOf(resource) == null)
        {
            return Invalid("Страницата на този ресурс не може да се снима.");
        }

        await _context.Entry(resource).Reference(r => r.License).LoadAsync(cancellationToken);
        return await StoreFileAsync(loaded, file, ResourcePageShots.CreditFor(resource), cancellationToken);
    }

    private async Task<ServiceResult<Resource>> StoreFileAsync(
        ServiceResult<Resource> loaded, UploadedFile? file, PictureCredit? credit, CancellationToken cancellationToken)
    {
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

        return await StoreAsync(loaded.Value!, buffer.AsSpan(0, length).ToArray(), credit, cancellationToken)
            ? loaded
            : Invalid(NotAllowedMessage);
    }

    // Puts the picture in the place of the present one; false when the bytes are not of an accepted picture
    private async Task<bool> StoreAsync(Resource resource, byte[] content, PictureCredit? credit, CancellationToken cancellationToken)
    {
        // From the bytes, never from the name; no GIF, which could blink among the cards
        if (QuestionImageFiles.DetectType(content) is not { ContentType: not "image/gif" } type)
        {
            return false;
        }

        var oldKey = resource.PictureKey;
        var key = $"{KeyPrefix}{Guid.NewGuid():N}{type.Extension}";
        await _storage.SaveAsync(key, new MemoryStream(content, writable: false), cancellationToken);

        try
        {
            resource.PictureKey = key;
            resource.PictureContentType = type.ContentType;
            resource.PictureCredit = credit;
            resource.PictureLookupOn = null;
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

        return true;
    }

    public async Task<ServiceResult<Resource>> RemoveAsync(
        int resourceId, string userId, bool isAdministrator, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(resourceId, userId, isAdministrator, cancellationToken);
        if (loaded.Succeeded)
        {
            await ClearAsync(loaded.Value!, cancellationToken);
        }

        return loaded;
    }

    public async Task<ServiceResult<Resource>> LookUpAsync(
        int resourceId, string userId, bool isAdministrator, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(resourceId, userId, isAdministrator, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var resource = loaded.Value!;
        try
        {
            return await FindAsync(resource, cancellationToken) is { } found
                && await StoreAsync(resource, found.Content, found.Credit, cancellationToken)
                    ? loaded
                    : Invalid("За този адрес няма картинка, която може да се използва свободно.");
        }
        catch (Exception ex) when (IsOutage(ex, cancellationToken))
        {
            return Invalid("Сайтът не отговори. Опитайте пак след малко.");
        }
    }

    public async Task<int> LookUpDueAsync(int max, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var due = await _context.Resources
            .Where(r => r.PictureLookupOn != null && r.PictureLookupOn <= now)
            .OrderBy(r => r.PictureLookupOn).ThenBy(r => r.Id)
            .Take(max)
            .ToListAsync(cancellationToken);

        foreach (var resource in due)
        {
            var url = resource.Url;
            FoundPicture? found = null;
            var outage = false;
            try
            {
                found = await FindAsync(resource, cancellationToken);
            }
            catch (Exception ex) when (IsOutage(ex, cancellationToken))
            {
                outage = true;
            }

            // The teacher may have changed the resource meanwhile: their picture stays, a new address waits its turn
            var entry = _context.Entry(resource);
            await entry.ReloadAsync(cancellationToken);
            if (entry.State == EntityState.Detached || resource.PictureLookupOn == null || resource.Url != url)
            {
                continue;
            }

            if (outage)
            {
                resource.PictureLookupOn = now - resource.CreatedOn < RetryUntil ? now + RetryAfter : null;
                await _context.SaveChangesAsync(cancellationToken);
            }
            else if (found == null || !await StoreAsync(resource, found.Content, found.Credit, cancellationToken))
            {
                await ClearAsync(resource, cancellationToken);
            }
        }

        return due.Count;
    }

    public async Task<MissingPictures> CountMissingAsync(CancellationToken cancellationToken = default) =>
        new((await FindMissingAsync(cancellationToken)).Count,
            await _context.Resources.CountAsync(r => r.PictureKey == null && r.PictureLookupOn != null, cancellationToken));

    public async Task<int> QueueMissingAsync(CancellationToken cancellationToken = default)
    {
        var ids = await FindMissingAsync(cancellationToken);
        var resources = await _context.Resources.Where(r => ids.Contains(r.Id)).ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        foreach (var resource in resources)
        {
            resource.PictureLookupOn = now;
        }

        await _context.SaveChangesAsync(cancellationToken);
        return resources.Count;
    }

    // The database narrows the addresses down; whether a picture can be looked up is decided by the sources
    private async Task<List<int>> FindMissingAsync(CancellationToken cancellationToken)
    {
        var candidates = await _context.Resources
            .Where(r => r.PictureKey == null && r.PictureLookupOn == null
                && (r.Url.ToLower().Contains("wikipedia.org/") || r.Url.ToLower().Contains("phet.colorado.edu/")))
            .Select(r => new { r.Id, r.Url })
            .ToListAsync(cancellationToken);

        return candidates.Where(r => ResourcePictureSources.Handles(r.Url)).Select(r => r.Id).ToList();
    }

    private async Task<FoundPicture?> FindAsync(Resource resource, CancellationToken cancellationToken) =>
        _sources.FirstOrDefault(s => s.Handles(resource.Url)) is { } source
            ? await source.FindAsync(resource.Url, cancellationToken)
            : null;

    // A request that took too long ends as a canceled one
    private static bool IsOutage(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    // No picture, and none to look for
    private async Task ClearAsync(Resource resource, CancellationToken cancellationToken)
    {
        var key = resource.PictureKey;
        resource.PictureKey = null;
        resource.PictureContentType = null;
        resource.PictureCredit = null;
        resource.PictureLookupOn = null;
        await _context.SaveChangesAsync(cancellationToken);
        if (key != null)
        {
            await _storage.DeleteAsync(key, CancellationToken.None);
        }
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
