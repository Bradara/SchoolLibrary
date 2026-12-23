using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Reading;

namespace SchoolLibrary.ViewModels;

/// <summary>The start page: the newest resources the visitor may see.</summary>
public class HomeIndexViewModel
{
    /// <summary>Two full rows of 4 cards.</summary>
    public const int NewestCount = 8;

    public IReadOnlyList<Resource> Newest { get; set; } = new List<Resource>();

    /// <summary>Which of them the signed-in user saved (empty for a visitor).</summary>
    public IReadOnlySet<int> FavoriteIds { get; set; } = new HashSet<int>();

    /// <summary>All resources the visitor may see, for "Виж всички".</summary>
    public int TotalCount { get; set; }

    /// <summary>One row of 4 course cards in each course section.</summary>
    public const int CourseCount = 4;

    /// <summary>The viewer's newest courses (empty for a guest).</summary>
    public SchoolLibrary.Services.Common.PagedResult<SchoolLibrary.Services.Courses.CourseListItem>? MyCourses { get; set; }

    /// <summary>The newest open and public courses the viewer sees.</summary>
    public SchoolLibrary.Services.Common.PagedResult<SchoolLibrary.Services.Courses.CourseListItem>? SharedCourses { get; set; }
}

public class FavoritesIndexViewModel
{
    public IReadOnlyList<Resource> Resources { get; set; } = new List<Resource>();

    public int Page { get; set; } = 1;
    public int TotalPages { get; set; }
    public int TotalCount { get; set; }
}

/// <summary>
/// What the heart button needs: which resource, whether it is saved, and where to go back to.
/// <paramref name="Compact"/> draws only the icon (on a catalog card) instead of a small button.
/// </summary>
public record FavoriteButtonModel(int ResourceId, bool IsFavorite, string ReturnUrl, bool Compact = false);

/// <summary>A resource with the favorite information shown on its details page.</summary>
public class ResourceDetailsViewModel
{
    public Resource Resource { get; set; } = null!;

    /// <summary>The path bar of a lesson (its steps); null for other resources and for lessons without steps.</summary>
    public LessonPathBarModel? LessonPath { get; set; }

    /// <summary>The course bar, when the page was opened from a course and the resource is an item of it.</summary>
    public CoursePathBarModel? CoursePath { get; set; }

    public bool IsFavorite { get; set; }

    /// <summary>How many users saved the resource.</summary>
    public int FavoriteCount { get; set; }

    /// <summary>Sanitized HTML of an uploaded Markdown file, shown inline; null for other resources.</summary>
    public string? MarkdownHtml { get; set; }

    /// <summary>True when the Markdown has formulas, so the page loads KaTeX.</summary>
    public bool MarkdownHasMath => MarkdownFeatures.HasMath(MarkdownHtml);

    /// <summary>True when the Markdown has Mermaid diagrams, so the page loads Mermaid.</summary>
    public bool MarkdownHasDiagrams => MarkdownFeatures.HasDiagrams(MarkdownHtml);

    // The comments under the resource (one page, newest first)
    public IReadOnlyList<Comment> Comments { get; set; } = new List<Comment>();
    public int CommentPage { get; set; } = 1;
    public int CommentTotalPages { get; set; }
    public int CommentTotal { get; set; }

    // Shown again after a comment was refused, so the user does not lose the text
    public string? CommentError { get; set; }
    public string? CommentDraft { get; set; }

    /// <summary>Where the signed-in user stopped reading this book (EPUB only); null otherwise.</summary>
    public ReadingPositionInfo? ReadingPosition { get; set; }

    /// <summary>Whether the current user may change who sees the resource (its owner, or an administrator for a resource without one).</summary>
    public bool CanChangeAudience { get; set; }
}
