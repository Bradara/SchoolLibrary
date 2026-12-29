using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources.Pictures;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Resources;

/// <summary>Puts pictures on resources and takes them off: the file and the row together.</summary>
internal sealed class ResourcePictureStore
{
    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;

    public ResourcePictureStore(ApplicationDbContext context, IFileStorage storage)
    {
        _context = context;
        _storage = storage;
    }

    /// <summary>Puts the picture in the place of the present one; false when the bytes are not of an accepted picture.</summary>
    public async Task<bool> StoreAsync(Resource resource, byte[] content, PictureCredit? credit, CancellationToken cancellationToken)
    {
        // From the bytes, never from the name; no GIF, which could blink among the cards
        if (QuestionImageFiles.DetectType(content) is not { ContentType: not "image/gif" } type)
        {
            return false;
        }

        var oldKey = resource.PictureKey;
        var key = $"{ResourcePictureService.KeyPrefix}{Guid.NewGuid():N}{type.Extension}";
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

    /// <summary>No picture, and none to look for.</summary>
    public async Task ClearAsync(Resource resource, CancellationToken cancellationToken)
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
}
