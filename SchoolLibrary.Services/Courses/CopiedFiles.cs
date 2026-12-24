using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// The stored files made while a course is copied: each gets a key of its own, so deleting one course never empties
/// the other, and all of them are deleted again when the copy fails.
/// </summary>
internal sealed class CopiedFiles
{
    private readonly IFileStorage _storage;
    private readonly bool _onlyCheck;
    private readonly List<string> _keys = new();

    /// <summary>With <paramref name="onlyCheck"/> nothing is written: for a preview, which only finds what is missing.</summary>
    public CopiedFiles(IFileStorage storage, bool onlyCheck)
    {
        _storage = storage;
        _onlyCheck = onlyCheck;
    }

    /// <summary>What could not be copied because its file is gone from the storage, in words for the teacher.</summary>
    public List<string> Missing { get; } = new();

    /// <summary>The key of the new file, or null when no file is stored under the old key.</summary>
    public async Task<string?> CopyAsync(string key, CancellationToken cancellationToken)
    {
        if (_onlyCheck)
        {
            return await _storage.ExistsAsync(key, cancellationToken) ? key : null;
        }

        await using var stored = await _storage.OpenReadAsync(key, cancellationToken);
        if (stored == null)
        {
            return null;
        }

        // The object storage needs to know the length, which a stream from the network does not tell
        using var content = new MemoryStream();
        await stored.CopyToAsync(content, cancellationToken);
        content.Position = 0;

        // Same folder and extension: "resources/{guid}.pdf", "covers/{guid}.jpg"
        var newKey = $"{key[..(key.LastIndexOf('/') + 1)]}{Guid.NewGuid():N}{Path.GetExtension(key)}";
        // Remembered before writing: a write that fails halfway may leave a part of the file
        _keys.Add(newKey);
        await _storage.SaveAsync(newKey, content, cancellationToken);
        return newKey;
    }

    /// <summary>Deletes the new files, when no row will point to them.</summary>
    public async Task DiscardAsync()
    {
        foreach (var key in _keys)
        {
            await _storage.DeleteAsync(key, CancellationToken.None);
        }
    }
}
