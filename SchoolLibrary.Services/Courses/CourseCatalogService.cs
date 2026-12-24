using System.Linq.Expressions;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>The course list; every query starts from <see cref="CourseRights.VisibleTo"/>.</summary>
public class CourseCatalogService : ICourseCatalogService
{
    private static readonly StringComparer Bulgarian = StringComparer.Create(CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);

    private readonly ApplicationDbContext _context;

    public CourseCatalogService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<CourseListItem>> SearchAsync(CourseFilter filter, ResourceViewer viewer)
    {
        var query = Filtered(filter, viewer, filter.Scope);
        var total = await query.CountAsync();

        var pageSize = Math.Clamp(filter.PageSize, 1, CourseFilter.MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        var page = Math.Clamp(filter.Page, 1, totalPages);

        var ordered = filter.Sort == CourseSort.Title
            ? query.OrderBy(c => c.Title).ThenBy(c => c.Id)
            : query.OrderByDescending(c => c.CreatedOn).ThenByDescending(c => c.Id);

        var userId = viewer.UserId;
        var courses = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(c => c.Owner)
            .Include(c => c.Categories)
            .Include(c => c.GradeLevels)
            .Include(c => c.Members.Where(m => m.UserId == userId))
            .AsSplitQuery()
            .ToListAsync();

        // The course's teachers are in no group: they get the count of what is shown to anybody
        var roles = courses.ToDictionary(c => c.Id, c => CourseRights.RoleOf(c, viewer, c.Members.FirstOrDefault()));
        var taught = roles.Where(r => CourseRights.SeesHidden(r.Value)).Select(r => r.Key).ToList();
        var topicCounts = await CountTopicsAsync(taught, CourseVisibility.PublishedTopic());
        foreach (var (id, count) in await CountTopicsAsync(roles.Keys.Except(taught).ToList(), CourseVisibility.ShownTopic(userId)))
        {
            topicCounts.Add(id, count);
        }

        var items = courses.Select(c => new CourseListItem(
                c.Id,
                c.Title,
                c.Description,
                c.Access,
                c.Owner?.FullName,
                c.Categories.OrderBy(s => s.Name, Bulgarian).ToList(),
                c.GradeLevels.OrderBy(g => g.Number).ToList(),
                topicCounts.GetValueOrDefault(c.Id),
                roles[c.Id],
                c.ArchivedOn != null,
                c.IsHiddenByAdmin,
                c.CreatedOn))
            .ToList();

        return new PagedResult<CourseListItem>(items, total, page, pageSize);
    }

    private async Task<Dictionary<int, int>> CountTopicsAsync(List<int> courseIds, Expression<Func<CourseTopic, bool>> shown) =>
        courseIds.Count == 0
            ? new Dictionary<int, int>()
            : await _context.CourseTopics
                .Where(shown)
                .Where(t => courseIds.Contains(t.CourseId) && !t.IsAnnouncements)
                .GroupBy(t => t.CourseId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Key, g => g.Count);

    public async Task<IReadOnlyList<SubjectFacet>> GetSubjectFacetsAsync(CourseFilter filter, ResourceViewer viewer)
    {
        var withoutSubject = filter with { CategoryId = null };

        // A course is linked to a subject only once, so counting the links counts the courses
        var rows = await Filtered(withoutSubject, viewer, filter.Scope)
            .SelectMany(c => c.Categories)
            .GroupBy(c => new { c.Id, c.Name, c.Icon, c.Color })
            .Select(g => new { g.Key.Id, g.Key.Name, g.Key.Icon, g.Key.Color, Count = g.Count() })
            .ToListAsync();

        var without = await Filtered(withoutSubject with { CategoryId = CourseFilter.NoSubject }, viewer, filter.Scope).CountAsync();

        return rows
            .Select(r => new SubjectFacet(r.Id, r.Name, r.Icon, r.Color, r.Count))
            .OrderBy(r => r.Name, Bulgarian)
            .Concat(without > 0
                ? [new SubjectFacet(CourseFilter.NoSubject, CourseFilter.NoSubjectName,
                    SubjectAppearance.DefaultIcon, SubjectAppearance.DefaultColor, without)]
                : Array.Empty<SubjectFacet>())
            .ToList();
    }

    public async Task<CourseScopeCounts> GetScopeCountsAsync(CourseFilter filter, ResourceViewer viewer) =>
        new(
            await Filtered(filter, viewer, CourseScope.Mine).CountAsync(),
            await Filtered(filter, viewer, CourseScope.Shared).CountAsync(),
            viewer.IsAdministrator ? await Filtered(filter, viewer, CourseScope.All).CountAsync() : 0,
            viewer.UserId == null ? 0 : await Filtered(filter, viewer, CourseScope.Archive).CountAsync());

    /// <summary>The search text on one line, lower case and at most <see cref="CourseFilter.MaxSearchLength"/> long; null when empty.</summary>
    public static string? NormalizeSearch(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return null;
        }

        var term = string.Join(' ', search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (term.Length > CourseFilter.MaxSearchLength ? term[..CourseFilter.MaxSearchLength] : term).ToLower();
    }

    private IQueryable<Course> Filtered(CourseFilter filter, ResourceViewer viewer, CourseScope scope)
    {
        var query = InScope(_context.Courses.AsNoTracking().VisibleTo(viewer), viewer, scope);

        var term = NormalizeSearch(filter.Search);
        if (term != null)
        {
            query = query.Where(c => c.Title.ToLower().Contains(term)
                || (c.Description != null && c.Description.ToLower().Contains(term)));
        }

        if (filter.CategoryId is { } categoryId)
        {
            query = categoryId == CourseFilter.NoSubject
                ? query.Where(c => !c.Categories.Any())
                : query.Where(c => c.Categories.Any(s => s.Id == categoryId));
        }

        if (filter.GradeLevelId is { } gradeLevelId)
        {
            query = query.Where(c => c.GradeLevels.Any(g => g.Id == gradeLevelId));
        }

        return query;
    }

    private static IQueryable<Course> InScope(IQueryable<Course> query, ResourceViewer viewer, CourseScope scope)
    {
        var userId = viewer.UserId;
        if (scope == CourseScope.All && !viewer.IsAdministrator)
        {
            scope = CourseScope.Mine;
        }

        switch (scope)
        {
            case CourseScope.Shared:
                return query.Where(c => c.ArchivedOn == null && c.Access != CourseAccess.Private);
            case CourseScope.All:
                return query.Where(c => c.ArchivedOn == null);
            case CourseScope.Archive:
                if (userId == null)
                {
                    return query.Where(c => false);
                }

                return viewer.IsAdministrator
                    ? query.Where(c => c.ArchivedOn != null)
                    : query.Where(c => c.ArchivedOn != null && (c.OwnerId == userId || c.Members.Any(m => m.UserId == userId)));
            default:
                if (userId == null)
                {
                    return query.Where(c => false);
                }

                return query.Where(c => c.ArchivedOn == null && (c.OwnerId == userId || c.Members.Any(m => m.UserId == userId)));
        }
    }
}
