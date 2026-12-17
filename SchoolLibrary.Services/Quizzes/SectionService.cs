using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Quizzes;

public class SectionService : ISectionService
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 1000;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 100;

    private readonly ApplicationDbContext _context;

    public SectionService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<SectionListItem>> GetManagedAsync(string? ownerId, int page, int pageSize = 10, SectionFilter? filter = null)
    {
        // The list shows the top level of the tree; subsections are reached through their parent
        var query = ApplyFilter(TopLevel(ownerId), filter ?? SectionFilter.None);

        var totalCount = await query.CountAsync();

        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        page = Math.Clamp(page, 1, Math.Max(totalPages, 1));

        var sections = await query
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .Include(s => s.Categories)
            .Include(s => s.GradeLevels)
            .Include(s => s.Owner)
            .AsSplitQuery()
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<SectionListItem>(await BuildItemsAsync(sections), totalCount, page, pageSize);
    }

    public async Task<IReadOnlyList<SubjectFacet>> GetSubjectFacetsAsync(string? ownerId, SectionFilter? filter = null)
    {
        var withoutSubject = (filter ?? SectionFilter.None) with { CategoryId = null };

        // A section is linked to a subject only once, so counting the links counts the sections
        var rows = await ApplyFilter(TopLevel(ownerId), withoutSubject)
            .SelectMany(s => s.Categories)
            .GroupBy(c => new { c.Id, c.Name, c.Icon, c.Color })
            .Select(g => new { g.Key.Id, g.Key.Name, g.Key.Icon, g.Key.Color, Count = g.Count() })
            .ToListAsync();

        // The sections still without a subject come last, as if it were one, so that they can be found and completed
        var without = await ApplyFilter(TopLevel(ownerId), withoutSubject with { CategoryId = SectionFilter.NoSubject }).CountAsync();

        // Ordered here, so that the order follows Bulgarian rules whatever the database collation is
        var bulgarian = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);
        return rows
            .Select(r => new SubjectFacet(r.Id, r.Name, r.Icon, r.Color, r.Count))
            .OrderBy(r => r.Name, bulgarian)
            .Concat(without > 0
                ? [new SubjectFacet(SectionFilter.NoSubject, SectionFilter.NoSubjectName,
                    SubjectAppearance.DefaultIcon, SubjectAppearance.DefaultColor, without)]
                : Array.Empty<SubjectFacet>())
            .ToList();
    }

    private IQueryable<Section> TopLevel(string? ownerId)
        => _context.Sections.AsNoTracking()
            .Where(s => s.ParentId == null && (ownerId == null || s.OwnerId == ownerId));

    private static IQueryable<Section> ApplyFilter(IQueryable<Section> query, SectionFilter filter)
    {
        var term = NormalizeSearch(filter.Search);
        if (term != null)
        {
            // A topic is often a subsection ("Дроби" under "Математика 5. клас"), so its name is searched too
            query = query.Where(s => s.Name.ToLower().Contains(term)
                || (s.Description != null && s.Description.ToLower().Contains(term))
                || s.Children.Any(c => c.Name.ToLower().Contains(term)));
        }

        if (filter.CategoryId is { } categoryId)
        {
            query = categoryId == SectionFilter.NoSubject
                ? query.Where(s => !s.Categories.Any())
                : query.Where(s => s.Categories.Any(c => c.Id == categoryId));
        }

        if (filter.GradeLevelId is { } gradeLevelId)
        {
            query = query.Where(s => s.GradeLevels.Any(g => g.Id == gradeLevelId));
        }

        return query;
    }

    /// <summary>The search text on one line, lower case and at most <see cref="MaxSearchLength"/> long; null when empty.</summary>
    public static string? NormalizeSearch(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return null;
        }

        var term = string.Join(' ', search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (term.Length > MaxSearchLength)
        {
            term = term[..MaxSearchLength];
        }

        return term.ToLower();
    }

    public async Task<IReadOnlyList<SectionListItem>> GetChildrenAsync(int parentId)
    {
        var children = await _context.Sections.AsNoTracking()
            .Where(s => s.ParentId == parentId)
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .ToListAsync();

        return await BuildItemsAsync(children);
    }

    public async Task<IReadOnlyList<Section>> GetAllForOwnerAsync(string? ownerId, int? categoryId = null, int? gradeLevelId = null)
    {
        var all = await _context.Sections.AsNoTracking()
            .Where(s => ownerId == null || s.OwnerId == ownerId)
            .Include(s => s.Owner)
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .ToListAsync();

        if (categoryId == null && gradeLevelId == null)
        {
            return all;
        }

        var roots = (await ApplyFilter(TopLevel(ownerId), new SectionFilter(null, categoryId, gradeLevelId))
            .Select(s => s.Id)
            .ToListAsync()).ToHashSet();

        // A subsection belongs to the tree of its root: walk up the parents (in memory, all are loaded)
        var byId = all.ToDictionary(s => s.Id);
        return all.Where(s => roots.Contains(RootOf(s, byId))).ToList();
    }

    private static int RootOf(Section section, IReadOnlyDictionary<int, Section> byId)
    {
        var current = section;
        for (var guard = 0; current.ParentId is { } parentId && byId.TryGetValue(parentId, out var parent) && guard < 100; guard++)
        {
            current = parent;
        }

        return current.Id;
    }

    public async Task<Section?> GetByIdAsync(int id)
        => await _context.Sections.AsNoTracking()
            .Include(s => s.Categories)
            .Include(s => s.GradeLevels)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == id);

    public async Task<IReadOnlyList<Section>> GetAncestorsAsync(int id)
    {
        var chain = new List<Section>();
        var current = await _context.Sections.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        var parentId = current?.ParentId;

        // Walk up to the root; a depth guard protects against an unexpected cycle. The root carries the
        // subjects and grades of the whole tree, so they come with every ancestor.
        for (var guard = 0; parentId != null && guard < 100; guard++)
        {
            var parent = await _context.Sections.AsNoTracking()
                .Include(s => s.Categories)
                .Include(s => s.GradeLevels)
                .AsSplitQuery()
                .FirstOrDefaultAsync(s => s.Id == parentId);
            if (parent == null)
            {
                break;
            }

            chain.Add(parent);
            parentId = parent.ParentId;
        }

        chain.Reverse();
        return chain;
    }

    // Loads the question and subsection counts for a set of sections (grouped, in-memory-provider friendly)
    private async Task<List<SectionListItem>> BuildItemsAsync(List<Section> sections)
    {
        var ids = sections.Select(s => s.Id).ToList();

        var questionCounts = await _context.Questions
            .Where(q => q.SectionId != null && ids.Contains(q.SectionId.Value))
            .GroupBy(q => q.SectionId!.Value)
            .Select(g => new { SectionId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.SectionId, g => g.Count);

        var childCounts = await _context.Sections
            .Where(s => s.ParentId != null && ids.Contains(s.ParentId.Value))
            .GroupBy(s => s.ParentId!.Value)
            .Select(g => new { ParentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ParentId, g => g.Count);

        return sections
            .Select(s => new SectionListItem(s, questionCounts.GetValueOrDefault(s.Id), childCounts.GetValueOrDefault(s.Id)))
            .ToList();
    }

    public async Task<ServiceResult<Section>> CreateAsync(SectionInput input, string ownerId, int? parentId = null)
    {
        var validation = Validate(input);
        if (validation != null)
        {
            return ServiceResult<Section>.Failure(ServiceError.Invalid, validation);
        }

        if (parentId != null && !await _context.Sections.AnyAsync(s => s.Id == parentId))
        {
            return ServiceResult<Section>.Failure(ServiceError.Invalid, "Родителският раздел не е намерен.");
        }

        var tags = await LoadTagsAsync(input);
        if (tags.Error != null)
        {
            return ServiceResult<Section>.Failure(ServiceError.Invalid, tags.Error);
        }

        var section = new Section
        {
            Name = input.Name.Trim(),
            Description = Clean(input.Description),
            ParentId = parentId,
            OwnerId = ownerId,
            CreatedOn = DateTime.UtcNow
        };

        // A subsection takes the subjects and grades of its root
        if (parentId == null)
        {
            SetTags(section, tags.Categories, tags.GradeLevels);
        }

        _context.Sections.Add(section);
        await _context.SaveChangesAsync();

        return ServiceResult<Section>.Success(section);
    }

    public async Task<ServiceResult<Section>> UpdateAsync(int id, SectionInput input, string userId, bool isAdministrator, int? parentId = null)
    {
        var section = await _context.Sections
            .Include(s => s.Categories)
            .Include(s => s.GradeLevels)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == id);
        if (section == null)
        {
            return ServiceResult<Section>.Failure(ServiceError.NotFound, "Разделът не е намерен.");
        }

        if (!SectionPermissions.CanManage(section, userId, isAdministrator))
        {
            return ServiceResult<Section>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        var validation = Validate(input);
        if (validation != null)
        {
            return ServiceResult<Section>.Failure(ServiceError.Invalid, validation);
        }

        if (parentId != null)
        {
            if (parentId == id)
            {
                return ServiceResult<Section>.Failure(ServiceError.Invalid, "Разделът не може да е родител на себе си.");
            }

            if (!await _context.Sections.AnyAsync(s => s.Id == parentId))
            {
                return ServiceResult<Section>.Failure(ServiceError.Invalid, "Родителският раздел не е намерен.");
            }

            if (await WouldCycleAsync(id, parentId.Value))
            {
                return ServiceResult<Section>.Failure(ServiceError.Invalid, "Не може да преместите раздел в негов подраздел.");
            }
        }

        var tags = await LoadTagsAsync(input);
        if (tags.Error != null)
        {
            return ServiceResult<Section>.Failure(ServiceError.Invalid, tags.Error);
        }

        section.Name = input.Name.Trim();
        section.Description = Clean(input.Description);
        section.ParentId = parentId;
        if (parentId != null)
        {
            // Moved under another section: it takes the subjects and grades of its new root
            SetTags(section, [], []);
        }
        else
        {
            SetTags(section, tags.Categories, tags.GradeLevels);
        }

        await _context.SaveChangesAsync();

        return ServiceResult<Section>.Success(section);
    }

    // True when moving a section under newParentId would make a cycle (the new parent is the section
    // itself or one of its descendants)
    private async Task<bool> WouldCycleAsync(int sectionId, int newParentId)
    {
        int? currentId = newParentId;
        for (var guard = 0; currentId != null && guard < 100; guard++)
        {
            if (currentId == sectionId)
            {
                return true;
            }

            currentId = await _context.Sections.AsNoTracking()
                .Where(s => s.Id == currentId)
                .Select(s => s.ParentId)
                .FirstOrDefaultAsync();
        }

        return false;
    }

    public async Task<IReadOnlyList<Section>> GetParentCandidatesAsync(int sectionId, string? ownerId)
    {
        var all = await _context.Sections.AsNoTracking()
            .Where(s => ownerId == null || s.OwnerId == ownerId)
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .ToListAsync();

        // Exclude the section itself and everything beneath it (those would form a cycle)
        var excluded = new HashSet<int> { sectionId };
        bool grew;
        do
        {
            grew = false;
            foreach (var s in all)
            {
                if (s.ParentId != null && excluded.Contains(s.ParentId.Value) && excluded.Add(s.Id))
                {
                    grew = true;
                }
            }
        }
        while (grew);

        return all.Where(s => !excluded.Contains(s.Id)).ToList();
    }

    public async Task<ServiceResult<Section>> DeleteAsync(int id, string userId, bool isAdministrator)
    {
        var section = await _context.Sections.FirstOrDefaultAsync(s => s.Id == id);
        if (section == null)
        {
            return ServiceResult<Section>.Failure(ServiceError.NotFound, "Разделът не е намерен.");
        }

        if (!SectionPermissions.CanManage(section, userId, isAdministrator))
        {
            return ServiceResult<Section>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        if (await _context.Sections.AnyAsync(s => s.ParentId == id))
        {
            return ServiceResult<Section>.Failure(ServiceError.Conflict,
                "Разделът съдържа подраздели и не може да бъде изтрит.");
        }

        if (await _context.Questions.AnyAsync(q => q.SectionId == id))
        {
            return ServiceResult<Section>.Failure(ServiceError.Conflict,
                "Разделът съдържа въпроси и не може да бъде изтрит.");
        }

        _context.Sections.Remove(section);
        await _context.SaveChangesAsync();

        return ServiceResult<Section>.Success(section);
    }

    private sealed record Tags(List<Category>? Categories, List<GradeLevel>? GradeLevels, string? Error);

    // The chosen subjects and grades from the database (null = not given); an unknown id is an error
    private async Task<Tags> LoadTagsAsync(SectionInput input)
    {
        List<Category>? categories = null;
        if (input.CategoryIds != null)
        {
            var ids = input.CategoryIds.Distinct().ToList();
            categories = await _context.Categories.Where(c => ids.Contains(c.Id)).ToListAsync();
            if (categories.Count != ids.Count)
            {
                return new Tags(null, null, "Избран е непознат предмет.");
            }
        }

        List<GradeLevel>? grades = null;
        if (input.GradeLevelIds != null)
        {
            var ids = input.GradeLevelIds.Distinct().ToList();
            grades = await _context.GradeLevels.Where(g => ids.Contains(g.Id)).ToListAsync();
            if (grades.Count != ids.Count)
            {
                return new Tags(null, null, "Избран е непознат клас.");
            }
        }

        return new Tags(categories, grades, null);
    }

    // Null leaves that list as it is; a link that stays is not touched (only the differences are written)
    private static void SetTags(Section section, List<Category>? categories, List<GradeLevel>? grades)
    {
        if (categories != null)
        {
            Replace(section.Categories, categories, c => c.Id);
        }

        if (grades != null)
        {
            Replace(section.GradeLevels, grades, g => g.Id);
        }
    }

    private static void Replace<T>(ICollection<T> current, List<T> wanted, Func<T, int> id)
    {
        var wantedIds = wanted.Select(id).ToHashSet();
        foreach (var item in current.Where(c => !wantedIds.Contains(id(c))).ToList())
        {
            current.Remove(item);
        }

        var currentIds = current.Select(id).ToHashSet();
        foreach (var item in wanted.Where(w => !currentIds.Contains(id(w))))
        {
            current.Add(item);
        }
    }

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Validate(SectionInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            return "Името на раздела е задължително.";
        }

        if (input.Name.Trim().Length > MaxNameLength)
        {
            return $"Името не може да бъде по-дълго от {MaxNameLength} символа.";
        }

        if (input.Description != null && input.Description.Trim().Length > MaxDescriptionLength)
        {
            return $"Описанието не може да бъде по-дълго от {MaxDescriptionLength} символа.";
        }

        return null;
    }
}
