using System.Security.Claims;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Courses;

namespace SchoolLibrary.Services.Resources;

/// <summary>
/// Who is looking at the catalog: the user's id, the audience groups they belong to and whether they
/// are an administrator. Every query that shows resources is filtered with it.
/// </summary>
public sealed record ResourceViewer(string? UserId, ResourceAudience Audience, bool IsAdministrator)
{
    /// <summary>A visitor who is not signed in.</summary>
    public static ResourceViewer Anonymous { get; } = new(null, ResourceAudience.Guests, false);

    /// <summary>
    /// The viewer for a signed-in or anonymous user. A signed-in user also sees what guests see
    /// (they could sign out to see it anyway); a user without a role group (for example only "User")
    /// sees only that.
    /// </summary>
    public static ResourceViewer For(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            return Anonymous;
        }

        var audience = ResourceAudience.Guests;
        if (user.IsInRole(Roles.Student)) audience |= ResourceAudience.Students;
        if (user.IsInRole(Roles.Parent)) audience |= ResourceAudience.Parents;
        if (user.IsInRole(Roles.Teacher)) audience |= ResourceAudience.Teachers;

        return new ResourceViewer(
            user.FindFirstValue(ClaimTypes.NameIdentifier),
            audience,
            user.IsInRole(Roles.Administrator));
    }
}

/// <summary>The rule "who may see a resource": the owner, an administrator, or a member of a chosen group.</summary>
public static class ResourceVisibility
{
    /// <summary>Only the known flags; anything else that came with a form is dropped.</summary>
    public static ResourceAudience Clean(ResourceAudience audience) => audience & ResourceAudience.Everyone;

    /// <summary>The audience made of the groups ticked in a form.</summary>
    public static ResourceAudience Combine(IEnumerable<ResourceAudience>? groups) =>
        Clean((groups ?? Enumerable.Empty<ResourceAudience>()).Aggregate(ResourceAudience.None, (all, g) => all | g));

    /// <summary>
    /// The rule in memory, for resources of the catalog. A course's own resource needs the course's members,
    /// topics and items, so here only an administrator and its owner see it: ask <see cref="VisibleTo"/> instead.
    /// </summary>
    public static bool CanView(Resource resource, ResourceViewer viewer) =>
        viewer.IsAdministrator
        || (viewer.UserId != null && resource.OwnerId == viewer.UserId)
        || (resource.CourseId == null && (resource.Audience & viewer.Audience) != ResourceAudience.None);

    /// <summary>
    /// Who sees a resource, in SQL. A catalog resource: the owner, an administrator or a chosen group.
    /// A course's own resource (the audience does not apply): the owner, an administrator, the course's teachers,
    /// and those who read the course (its active members, or everyone at a public course) while the resource is
    /// in a visible item of a visible topic, or is a step of a lesson that is.
    /// </summary>
    public static IQueryable<Resource> VisibleTo(this IQueryable<Resource> query, ResourceViewer viewer)
    {
        if (viewer.IsAdministrator)
        {
            return query;
        }

        var audience = viewer.Audience;
        var userId = viewer.UserId;
        var shown = CourseVisibility.ShownItem(userId);
        if (userId == null)
        {
            return query.Where(r => r.CourseId == null
                ? (r.Audience & audience) != ResourceAudience.None
                : !r.Course!.IsHiddenByAdmin && r.Course.Access == CourseAccess.Public
                    && r.Course.Topics.SelectMany(t => t.Items).AsQueryable().Where(shown).Any(i =>
                        i.ResourceId == r.Id || (i.Resource != null && i.Resource.Steps.Any(s => s.ResourceId == r.Id))));
        }

        return query.Where(r => r.OwnerId == userId || (r.CourseId == null
            ? (r.Audience & audience) != ResourceAudience.None
            : r.Course!.OwnerId == userId
                || r.Course.Members.Any(m => m.UserId == userId && m.Role == CourseRole.Teacher)
                || (!r.Course.IsHiddenByAdmin
                    && (r.Course.Access == CourseAccess.Public
                        || r.Course.Members.Any(m => m.UserId == userId && m.Status == CourseMemberStatus.Active))
                    && r.Course.Topics.SelectMany(t => t.Items).AsQueryable().Where(shown).Any(i =>
                        i.ResourceId == r.Id || (i.Resource != null && i.Resource.Steps.Any(s => s.ResourceId == r.Id))))));
    }

    /// <summary>Only catalog resources: a course's own content is reached through the course.</summary>
    public static IQueryable<Resource> InCatalog(this IQueryable<Resource> query) => query.Where(r => r.CourseId == null);

    /// <summary>The groups (in display order) with their Bulgarian names.</summary>
    public static IReadOnlyList<(ResourceAudience Group, string Name)> Groups { get; } = new[]
    {
        (ResourceAudience.Guests, "Гости (без вход)"),
        (ResourceAudience.Students, "Ученици"),
        (ResourceAudience.Parents, "Родители"),
        (ResourceAudience.Teachers, "Учители")
    };

    /// <summary>A short description of an audience for badges and hints.</summary>
    public static string Describe(ResourceAudience audience)
    {
        audience = Clean(audience);
        return audience switch
        {
            ResourceAudience.Everyone => "Всички",
            ResourceAudience.SignedIn => "Само регистрирани",
            ResourceAudience.None => "Само аз",
            _ => string.Join(", ", Groups.Where(g => audience.HasFlag(g.Group)).Select(g => g.Name))
        };
    }
}
