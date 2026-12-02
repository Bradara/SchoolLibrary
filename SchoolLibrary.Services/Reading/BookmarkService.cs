using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Reading;

public class BookmarkService : IBookmarkService
{
    /// <summary>How many bookmarks a user can keep in one book.</summary>
    public const int MaxPerBook = 50;

    public const string DefaultLabel = "Отметка";

    private readonly ApplicationDbContext _context;

    public BookmarkService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<BookmarkInfo>> GetAsync(string userId, int resourceId)
    {
        return await _context.Bookmarks
            .AsNoTracking()
            .Where(b => b.UserId == userId && b.ResourceId == resourceId)
            .OrderBy(b => b.Percent)
            .ThenBy(b => b.CreatedOn)
            .ThenBy(b => b.Id)
            .Select(b => new BookmarkInfo(b.Id, b.Cfi, b.Label, b.Percent))
            .ToListAsync();
    }

    public async Task<ServiceResult<BookmarkInfo>> AddAsync(string userId, int resourceId, string? cfi, string? label, int percent)
    {
        cfi = cfi?.Trim();

        // The kind of the file decides what a valid place looks like: a CFI in a book, a block of a
        // Markdown document ("mdblock(12)"); other files have no bookmarks
        var contentType = await _context.ResourceFiles
            .Where(f => f.ResourceId == resourceId)
            .Select(f => f.ContentType)
            .FirstOrDefaultAsync();
        var isBook = contentType == EpubLocation.EpubContentType;
        var isDocument = MarkdownLocation.IsMarkdown(contentType);

        if (!isBook && !isDocument)
        {
            return ServiceResult<BookmarkInfo>.Failure(ServiceError.NotFound, "Книгата не е намерена.");
        }

        if (isBook ? !EpubLocation.IsValidCfi(cfi) : !MarkdownLocation.IsValid(cfi))
        {
            return ServiceResult<BookmarkInfo>.Failure(ServiceError.Invalid,
                isBook ? "Невалидна позиция в книгата." : "Невалидна позиция в документа.");
        }

        var mine = _context.Bookmarks.Where(b => b.UserId == userId && b.ResourceId == resourceId);

        var existing = await mine.AsNoTracking().FirstOrDefaultAsync(b => b.Cfi == cfi);
        if (existing != null)
        {
            return ServiceResult<BookmarkInfo>.Success(ToInfo(existing));
        }

        if (await mine.CountAsync() >= MaxPerBook)
        {
            return ServiceResult<BookmarkInfo>.Failure(ServiceError.Conflict,
                $"Можете да имате най-много {MaxPerBook} отметки в една книга. Изтрийте някоя от старите.");
        }

        var bookmark = new Bookmark
        {
            UserId = userId,
            ResourceId = resourceId,
            Cfi = cfi!,
            Label = CleanLabel(label),
            Percent = Math.Clamp(percent, 0, 100),
            CreatedOn = DateTime.UtcNow
        };
        _context.Bookmarks.Add(bookmark);
        await _context.SaveChangesAsync();

        return ServiceResult<BookmarkInfo>.Success(ToInfo(bookmark));
    }

    public async Task<ServiceResult> RemoveAsync(string userId, int bookmarkId)
    {
        var bookmark = await _context.Bookmarks.FirstOrDefaultAsync(b => b.Id == bookmarkId && b.UserId == userId);
        if (bookmark == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, "Отметката не е намерена.");
        }

        _context.Bookmarks.Remove(bookmark);
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    private static BookmarkInfo ToInfo(Bookmark b) => new(b.Id, b.Cfi, b.Label, b.Percent);

    // The label comes from the page text: one line, no control characters, cut to the column length
    public static string CleanLabel(string? label)
    {
        var text = ReaderText.OneLine(label, Bookmark.LabelMaxLength);
        return text.Length == 0 ? DefaultLabel : text;
    }
}
