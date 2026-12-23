using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Assignments;

/// <summary>Reading, checking and cleaning up the files of assignments.</summary>
internal static class AssignmentFiles
{
    public const string KeyPrefix = "assignments/";
    public const string PdfContentType = "application/pdf";

    public static bool IsPdf(ReadOnlySpan<byte> bytes) => bytes.StartsWith("%PDF-"u8);

    /// <summary>
    /// The content, or null when it is longer than <paramref name="maxBytes"/>. At most one byte over the limit is
    /// read, whatever the declared length says.
    /// </summary>
    public static async Task<byte[]?> ReadAsync(Stream content, int maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, maxBytes + 1L - buffer.Length)), cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes)
            {
                return null;
            }
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Marks the assignments with everything in them for removal (saved by the caller) and returns the keys of their
    /// stored files, to delete afterwards. The caller has checked that only drafts are left in them.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RemoveAsync(ApplicationDbContext context, IQueryable<Assignment> assignments)
    {
        var rows = await assignments
            .Include(a => a.Files)
            .Include(a => a.Submissions).ThenInclude(s => s.Files)
            .AsSplitQuery()
            .ToListAsync();
        var keys = rows.SelectMany(a => a.Files.Select(f => f.StorageKey)
                .Concat(a.Submissions.SelectMany(s => s.Files).Select(f => f.StorageKey)))
            .ToList();
        context.AssignmentSubmissions.RemoveRange(rows.SelectMany(a => a.Submissions));
        context.Assignments.RemoveRange(rows);
        return keys;
    }

    public static async Task DeleteStoredAsync(IFileStorage storage, IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            await storage.DeleteAsync(key);
        }
    }
}
