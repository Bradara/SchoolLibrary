using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Services.Courses;

/// <summary>The settings of a course as the owner fills them in. Null lists leave the subjects or grades as they are.</summary>
public sealed record CourseInput(
    string Title,
    string? Description,
    CourseAccess Access,
    int? LicenseId,
    bool RequireApproval = false,
    IReadOnlyCollection<int>? CategoryIds = null,
    IReadOnlyCollection<int>? GradeLevelIds = null);

/// <summary>A topic's name and short description.</summary>
public sealed record CourseTopicInput(string Title, string? Summary);

/// <summary>What a course item points to.</summary>
public enum CourseItemKind
{
    Resource,
    Quiz,
    Exam
}

/// <summary>Something to put in a topic.</summary>
public sealed record CourseTarget(CourseItemKind Kind, int Id);

/// <summary>A course as one viewer sees it: the settings they may know, what they may do, and the topics they may see.</summary>
public sealed record CourseView(
    int Id,
    string Title,
    string? Description,
    CourseAccess Access,
    CourseViewerRole Role,
    string? OwnerName,
    string? LicenseName,
    IReadOnlyList<string> Subjects,
    IReadOnlyList<string> Grades,
    bool IsArchived,
    bool IsHiddenByAdmin,
    bool ContentVisible,
    bool CanEditContent,
    bool CanEditSettings,
    bool CanManage,
    bool CanJoin,
    IReadOnlyList<CourseTopicView> Topics)
{
    public bool SeesHidden => CourseRights.SeesHidden(Role);
}

public sealed record CourseTopicView(
    int Id,
    int Number,
    string Title,
    string? Summary,
    bool IsHidden,
    IReadOnlyList<CourseItemView> Items);

/// <summary>
/// One item as the viewer sees it. The flags after <see cref="Note"/> matter only to the course's teachers:
/// why students may not see an item although it is not hidden.
/// </summary>
public sealed record CourseItemView(
    int Id,
    CourseItemKind Kind,
    int TargetId,
    string Title,
    string Icon,
    string Label,
    string? Note,
    bool IsHidden = false,
    bool IsAvailable = true,
    bool NotForStudents = false,
    bool FromCatalog = false,
    bool IsClosed = false,
    string? ClassName = null);
