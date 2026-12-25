using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources.Pictures;

namespace SchoolLibrary.Services.Resources;

public class ResourceService : IResourceService
{
    public const int TitleMaxLength = 100;
    public const int AuthorMaxLength = 100;
    public const int SourceMaxLength = 100;
    public const int DescriptionMaxLength = 1000;
    public const int UrlMaxLength = 500;

    private const string NotFoundMessage = "Ресурсът не е намерен.";
    private const string ForbiddenMessage = "Нямате права за това действие.";

    private readonly ApplicationDbContext _context;

    public ResourceService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<Resource>> SearchAsync(ResourceFilter filter)
    {
        var query = ApplyFilter(_context.Resources.AsNoTracking().VisibleTo(filter.Viewer), filter);

        var totalCount = await query.CountAsync();

        var pageSize = Math.Clamp(filter.PageSize, 1, ResourceFilter.MaxPageSize);
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        var page = Math.Clamp(filter.Page, 1, Math.Max(totalPages, 1));

        var items = await ApplySort(query, filter.SortOrder)
            .Include(r => r.Categories)
            .Include(r => r.GradeLevels)
            .Include(r => r.Owner)
            .Include(r => r.License)
            // The catalog card shows whether an uploaded file is a PDF, a book or a text
            .Include(r => r.File)
            .AsSplitQuery()
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<Resource>(items, totalCount, page, pageSize);
    }

    public async Task<CatalogFacets> GetCatalogFacetsAsync(ResourceFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var withoutKind = filter.Copy();
        withoutKind.Kind = null;
        var byKindRows = await ApplyFilter(_context.Resources.VisibleTo(filter.Viewer), withoutKind)
            .GroupBy(r => r.Kind)
            .Select(g => new { Kind = g.Key, Count = g.Count() })
            .ToListAsync();

        // Every kind is in the result, also with 0, so the switch can show all of them
        var byKind = Enum.GetValues<ResourceKind>().ToDictionary(k => k, _ => 0);
        foreach (var row in byKindRows)
        {
            byKind[row.Kind] = row.Count;
        }

        var withoutSubject = filter.Copy();
        withoutSubject.CategoryId = null;
        // A resource is linked to a subject only once, so counting the links counts the resources
        var subjectRows = await ApplyFilter(_context.Resources.VisibleTo(filter.Viewer), withoutSubject)
            .SelectMany(r => r.Categories)
            .GroupBy(c => new { c.Id, c.Name, c.Icon, c.Color })
            .Select(g => new { g.Key.Id, g.Key.Name, g.Key.Icon, g.Key.Color, Count = g.Count() })
            .ToListAsync();

        // Ordered here, so that the order follows Bulgarian rules whatever the database collation is
        var bulgarian = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);
        var subjects = subjectRows
            .Select(s => new SubjectFacet(s.Id, s.Name, s.Icon, s.Color, s.Count))
            .OrderBy(s => s.Name, bulgarian)
            .ToList();

        return new CatalogFacets(byKind, subjects);
    }

    public async Task<IReadOnlyList<ResourceOwnerOption>> GetOwnersAsync(ResourceViewer viewer)
    {
        var visible = _context.Resources.InCatalog().VisibleTo(viewer);

        return await _context.Users
            .AsNoTracking()
            .Where(u => visible.Any(r => r.OwnerId == u.Id))
            .OrderBy(u => u.FirstName)
            .ThenBy(u => u.LastName)
            .Select(u => new ResourceOwnerOption(u.Id, u.FirstName + " " + u.LastName))
            .ToListAsync();
    }

    public async Task<Resource?> GetDetailsAsync(int id, ResourceViewer viewer)
    {
        // In SQL: a course's own resource needs its course's members and items to decide
        return await CanViewAsync(id, viewer) ? await LoadDetailsAsync(id) : null;
    }

    public async Task<bool> CanViewAsync(int id, ResourceViewer viewer) =>
        await _context.Resources.VisibleTo(viewer).AnyAsync(r => r.Id == id);

    private async Task<Resource?> LoadDetailsAsync(int id)
    {
        return await _context.Resources
            .AsNoTracking()
            .Include(r => r.Categories)
            .Include(r => r.GradeLevels)
            .Include(r => r.Owner)
            .Include(r => r.License)
            .Include(r => r.File)
            .Include(r => r.Course)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id);
    }

    public async Task<ResourceFile?> GetFileAsync(int resourceId, ResourceViewer viewer)
    {
        var visible = _context.Resources.VisibleTo(viewer);

        return await _context.ResourceFiles
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.ResourceId == resourceId && visible.Any(r => r.Id == resourceId));
    }

    public async Task<Resource?> FindByUrlAsync(string url, int? courseId = null)
    {
        var normalized = UrlNormalizer.Normalize(url);
        if (normalized == null)
        {
            return null;
        }

        return await _context.Resources
            .AsNoTracking()
            .OrderBy(r => r.Id)
            .FirstOrDefaultAsync(r => r.CourseId == courseId && r.NormalizedUrl == normalized);
    }

    public async Task<ServiceResult<Resource>> GetForEditAsync(int id, string userId, bool isAdministrator)
    {
        var resource = await LoadDetailsAsync(id);
        if (resource == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, NotFoundMessage);
        }

        // Administrators may delete other people's resources but edit only those without an owner
        if (!ResourcePermissions.CanEdit(resource, userId, isAdministrator))
        {
            return ServiceResult<Resource>.Failure(ServiceError.Forbidden, ForbiddenMessage);
        }

        return ServiceResult<Resource>.Success(resource);
    }

    public async Task<ServiceResult<Resource>> GetForDeleteAsync(int id, string userId, bool isAdministrator)
    {
        var resource = await LoadDetailsAsync(id);
        if (resource == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, NotFoundMessage);
        }

        if (!ResourcePermissions.CanDelete(resource, userId, isAdministrator))
        {
            return ServiceResult<Resource>.Failure(ServiceError.Forbidden, ForbiddenMessage);
        }

        return ServiceResult<Resource>.Success(resource);
    }

    private const string UploadNeedsFileMessage = "Качен материал се добавя само с файл — от „Качи материал“.";

    public async Task<ServiceResult<Resource>> CreateAsync(ResourceInput input, string? ownerId)
    {
        // An uploaded resource is made only with its file (IResourceUploadService); without one it would be
        // a resource with no link and nothing to show
        if (input.Kind == ResourceKind.Upload)
        {
            return ServiceResult<Resource>.Failure(ServiceError.Invalid, UploadNeedsFileMessage);
        }

        // Made in a course: the creator must edit the course's content (checked before anything else is said)
        CourseTopic? topic = null;
        if (input.CourseTopicId is int topicId)
        {
            var found = await CoursePlacement.FindTopicAsync(_context, topicId, ownerId);
            if (!found.Succeeded)
            {
                return ServiceResult<Resource>.Failure(found.Error, found.Message!);
            }

            topic = found.Value;
        }

        var validation = Validate(input);
        if (validation != null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.Invalid, validation);
        }

        if (await IsDuplicateAsync(input.Url, topic?.CourseId, excludeId: null))
        {
            return ServiceResult<Resource>.Failure(ServiceError.Conflict, DuplicateMessage(topic?.CourseId));
        }

        var resource = new Resource
        {
            OwnerId = ownerId,
            CreatedOn = DateTime.UtcNow
        };

        var error = await ApplyInputAsync(resource, input);
        if (error != null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.Invalid, error);
        }

        if (topic != null)
        {
            await CoursePlacement.PlaceAsync(_context, topic, resource);
        }

        _context.Resources.Add(resource);
        await _context.SaveChangesAsync();

        return ServiceResult<Resource>.Success(resource);
    }

    public async Task<ServiceResult<Resource>> UpdateAsync(int id, ResourceInput input, string userId, bool isAdministrator)
    {
        var resource = await _context.Resources
            .Include(r => r.Categories)
            .Include(r => r.GradeLevels)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id);

        if (resource == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, NotFoundMessage);
        }

        if (!ResourcePermissions.CanEdit(resource, userId, isAdministrator))
        {
            return ServiceResult<Resource>.Failure(ServiceError.Forbidden, ForbiddenMessage);
        }

        // The kind follows the file: an uploaded resource stays uploaded and has no link (whatever the form sends),
        // and a resource with a link cannot become an uploaded one without a file
        if (resource.Kind == ResourceKind.Upload)
        {
            input.Kind = ResourceKind.Upload;
            input.Url = string.Empty;
        }
        else if (input.Kind == ResourceKind.Upload)
        {
            return ServiceResult<Resource>.Failure(ServiceError.Invalid, UploadNeedsFileMessage);
        }

        var validation = Validate(input);
        if (validation != null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.Invalid, validation);
        }

        if (await IsDuplicateAsync(input.Url, resource.CourseId, excludeId: id))
        {
            return ServiceResult<Resource>.Failure(ServiceError.Conflict, DuplicateMessage(resource.CourseId));
        }

        var error = await ApplyInputAsync(resource, input);
        if (error != null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.Invalid, error);
        }

        await _context.SaveChangesAsync();

        return ServiceResult<Resource>.Success(resource);
    }

    public async Task<ServiceResult<Resource>> SetAudienceAsync(int id, ResourceAudience audience, string userId, bool isAdministrator)
    {
        var resource = await _context.Resources.FirstOrDefaultAsync(r => r.Id == id);
        if (resource == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, NotFoundMessage);
        }

        // The same people who may edit the resource; this also works for uploads, which have no edit form
        if (!ResourcePermissions.CanEdit(resource, userId, isAdministrator))
        {
            return ServiceResult<Resource>.Failure(ServiceError.Forbidden, ForbiddenMessage);
        }

        if (resource.CourseId != null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.Invalid, "Кой вижда материал от курс, решава курсът.");
        }

        resource.Audience = ResourceVisibility.Clean(audience);
        await _context.SaveChangesAsync();

        return ServiceResult<Resource>.Success(resource);
    }

    public async Task<ServiceResult<Resource>> DeleteAsync(int id, string userId, bool isAdministrator)
    {
        var resource = await _context.Resources.FirstOrDefaultAsync(r => r.Id == id);
        if (resource == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, NotFoundMessage);
        }

        if (!ResourcePermissions.CanDelete(resource, userId, isAdministrator))
        {
            return ServiceResult<Resource>.Failure(ServiceError.Forbidden, ForbiddenMessage);
        }

        _context.Resources.Remove(resource);
        await _context.SaveChangesAsync();

        return ServiceResult<Resource>.Success(resource);
    }

    private static string DuplicateMessage(int? courseId) => courseId == null
        ? "Този материал вече съществува в библиотеката."
        : "Този материал вече е добавен в курса.";

    // Links are unique in the catalog (no course) and, separately, among the own materials of each course
    private async Task<bool> IsDuplicateAsync(string url, int? courseId, int? excludeId)
    {
        var normalized = UrlNormalizer.Normalize(url);
        return normalized != null
            && await _context.Resources.AnyAsync(r => r.CourseId == courseId && r.NormalizedUrl == normalized && r.Id != excludeId);
    }

    private static IQueryable<Resource> ApplyFilter(IQueryable<Resource> query, ResourceFilter filter)
    {
        // The catalog lists only its own resources: a course's content is reached through the course
        query = query.InCatalog();

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            // Lower-casing both sides makes the search case-insensitive in PostgreSQL as well
            var term = filter.SearchText.Trim().ToLower();
            query = query.Where(r => r.Title.ToLower().Contains(term) || r.Author.ToLower().Contains(term));
        }

        if (filter.Kind.HasValue)
        {
            var kind = filter.Kind.Value;
            query = query.Where(r => r.Kind == kind);
        }

        if (filter.CategoryId.HasValue)
        {
            var categoryId = filter.CategoryId.Value;
            query = query.Where(r => r.Categories.Any(c => c.Id == categoryId));
        }

        if (filter.GradeLevelId.HasValue)
        {
            var gradeLevelId = filter.GradeLevelId.Value;
            query = query.Where(r => r.GradeLevels.Any(g => g.Id == gradeLevelId));
        }

        if (!string.IsNullOrEmpty(filter.OwnerId))
        {
            var ownerId = filter.OwnerId;
            query = query.Where(r => r.OwnerId == ownerId);
        }

        if (filter.FromDate.HasValue)
        {
            // PostgreSQL timestamptz only accepts UTC values
            var from = DateTime.SpecifyKind(filter.FromDate.Value.Date, DateTimeKind.Utc);
            query = query.Where(r => r.CreatedOn >= from);
        }

        if (filter.ToDate.HasValue)
        {
            // The whole last day is included
            var endExclusive = DateTime.SpecifyKind(filter.ToDate.Value.Date.AddDays(1), DateTimeKind.Utc);
            query = query.Where(r => r.CreatedOn < endExclusive);
        }

        return query;
    }

    // Id as the last key keeps the order stable, so paging never repeats or skips a resource
    private static IQueryable<Resource> ApplySort(IQueryable<Resource> query, ResourceSortOrder sortOrder) =>
        sortOrder switch
        {
            ResourceSortOrder.DateAsc => query.OrderBy(r => r.CreatedOn).ThenBy(r => r.Id),
            ResourceSortOrder.TitleAsc => query.OrderBy(r => r.Title.ToLower()).ThenByDescending(r => r.CreatedOn).ThenBy(r => r.Id),
            ResourceSortOrder.TitleDesc => query.OrderByDescending(r => r.Title.ToLower()).ThenByDescending(r => r.CreatedOn).ThenBy(r => r.Id),
            ResourceSortOrder.AuthorAsc => query.OrderBy(r => r.Author.ToLower()).ThenByDescending(r => r.CreatedOn).ThenBy(r => r.Id),
            ResourceSortOrder.AuthorDesc => query.OrderByDescending(r => r.Author.ToLower()).ThenByDescending(r => r.CreatedOn).ThenBy(r => r.Id),
            ResourceSortOrder.OwnerAsc => query.OrderBy(r => r.Owner!.FirstName).ThenBy(r => r.Owner!.LastName).ThenByDescending(r => r.CreatedOn).ThenBy(r => r.Id),
            _ => query.OrderByDescending(r => r.CreatedOn).ThenBy(r => r.Id)
        };

    // Also used by the CSV import, so a file row must pass the same rules as the form
    internal static string? Validate(ResourceInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Title))
        {
            return "Заглавието е задължително.";
        }

        if (input.Title.Trim().Length > TitleMaxLength)
        {
            return $"Заглавието не може да бъде по-дълго от {TitleMaxLength} символа.";
        }

        if (string.IsNullOrWhiteSpace(input.Author))
        {
            return "Посочете автора на материала.";
        }

        if (input.Author.Trim().Length > AuthorMaxLength)
        {
            return $"Авторът не може да бъде по-дълъг от {AuthorMaxLength} символа.";
        }

        if (input.Source != null && input.Source.Trim().Length > SourceMaxLength)
        {
            return $"Източникът не може да бъде по-дълъг от {SourceMaxLength} символа.";
        }

        if (input.Description != null && input.Description.Trim().Length > DescriptionMaxLength)
        {
            return $"Описанието не може да бъде по-дълго от {DescriptionMaxLength} символа.";
        }

        // Uploaded resources have no user-entered link: the file is served from this site, not from a URL
        if (input.Kind != ResourceKind.Upload)
        {
            if (string.IsNullOrWhiteSpace(input.Url))
            {
                return "Уеб адресът е задължителен.";
            }

            if (input.Url.Trim().Length > UrlMaxLength)
            {
                return $"Уеб адресът не може да бъде по-дълъг от {UrlMaxLength} символа.";
            }

            // Only http(s) links are accepted: a "javascript:" link in an href would run script in the visitor's browser
            if (!Uri.TryCreate(input.Url.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return "Уеб адресът трябва да започва с http:// или https://.";
            }
        }

        if (input.LicenseId == null)
        {
            return "Изберете лиценз.";
        }

        if (input.CategoryIds.Count == 0)
        {
            return "Изберете поне един предмет.";
        }

        if (input.GradeLevelIds.Count == 0)
        {
            return "Изберете поне един клас.";
        }

        return null;
    }

    // Copies the validated input to the resource and loads the chosen subjects and grades
    private async Task<string?> ApplyInputAsync(Resource resource, ResourceInput input)
    {
        var categoryIds = input.CategoryIds.Distinct().ToList();
        var categories = await _context.Categories.Where(c => categoryIds.Contains(c.Id)).ToListAsync();
        if (categories.Count != categoryIds.Count)
        {
            return "Избран е несъществуващ предмет.";
        }

        var gradeLevelIds = input.GradeLevelIds.Distinct().ToList();
        var gradeLevels = await _context.GradeLevels.Where(g => gradeLevelIds.Contains(g.Id)).ToListAsync();
        if (gradeLevels.Count != gradeLevelIds.Count)
        {
            return "Избран е несъществуващ клас.";
        }

        var license = await _context.Licenses.FirstOrDefaultAsync(l => l.Id == input.LicenseId);
        if (license == null)
        {
            return "Избран е несъществуващ лиценз.";
        }

        resource.Title = input.Title.Trim();
        resource.Author = input.Author.Trim();
        resource.Source = string.IsNullOrWhiteSpace(input.Source) ? null : input.Source.Trim();
        resource.Description = input.Description?.Trim() ?? string.Empty;
        resource.Url = input.Url.Trim();
        var normalizedUrl = UrlNormalizer.Normalize(resource.Url);
        if (normalizedUrl != resource.NormalizedUrl
            && (resource.PictureCredit != null
                || (resource.PictureKey == null && resource.Kind != ResourceKind.Upload && ResourcePictureSources.Handles(resource.Url))))
        {
            // A new address: the background job finds its picture, or takes the one of the old address away
            resource.PictureLookupOn = DateTime.UtcNow;
        }

        resource.NormalizedUrl = normalizedUrl;
        resource.License = license;
        resource.Kind = input.Kind;
        resource.Audience = ResourceVisibility.Clean(input.Audience);

        resource.Categories.Clear();
        foreach (var category in categories)
        {
            resource.Categories.Add(category);
        }

        resource.GradeLevels.Clear();
        foreach (var gradeLevel in gradeLevels)
        {
            resource.GradeLevels.Add(gradeLevel);
        }

        return null;
    }
}
