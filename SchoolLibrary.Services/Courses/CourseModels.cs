using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Services.Courses;

/// <summary>The settings of a course as the owner fills them in. Null lists leave the subjects or grades as they are.</summary>
public sealed record CourseInput(
    string Title,
    string? Description,
    CourseAccess Access,
    int? LicenseId,
    IReadOnlyCollection<int>? CategoryIds = null,
    IReadOnlyCollection<int>? GradeLevelIds = null);

/// <summary>A topic's name and short description.</summary>
public sealed record CourseTopicInput(string Title, string? Summary);

/// <summary>What a course item points to.</summary>
public enum CourseItemKind
{
    Resource,
    Quiz,
    Exam,

    /// <summary>An assignment of this course: made in a topic, never picked from elsewhere.</summary>
    Assignment
}

/// <summary>Something to put in a topic.</summary>
public sealed record CourseTarget(CourseItemKind Kind, int Id);

/// <summary>
/// The course of another teacher that this one was copied from. <paramref name="CourseId"/> is set only when the viewer
/// may open it; <paramref name="AuthorName"/> is null once the author's profile is deleted.
/// </summary>
public sealed record CourseOrigin(string Title, string? AuthorName, int? CourseId);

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
    IReadOnlyList<CourseTopicView> Topics,
    bool IsPreview = false,
    int PendingCount = 0,
    CourseOrigin? BasedOn = null,
    bool CanCopy = false)
{
    public bool SeesHidden => CourseRights.SeesHidden(Role);

    /// <summary>A member (not the owner) may leave; also a student waiting for approval.</summary>
    public bool CanLeave => Role is CourseViewerRole.Student or CourseViewerRole.Pending
        or CourseViewerRole.Teacher or CourseViewerRole.TeacherAdministrator;

    /// <summary>The member page is for the course's teachers and administrators.</summary>
    public bool SeesMembers => CourseRights.SeesMembers(Role);
}

/// <summary>
/// A topic as the viewer sees it. The announcements topic is first and has no number; the others count from 1.
/// <see cref="ShownFrom"/> is only for the course's teachers: when the students will start to see it (UTC).
/// </summary>
public sealed record CourseTopicView(
    int Id,
    int Number,
    string Title,
    string? Summary,
    bool IsHidden,
    IReadOnlyList<CourseItemView> Items,
    bool IsAnnouncements = false,
    DateTime? ShownFrom = null)
{
    /// <summary>Hidden, or waiting for its time: the students do not see it now.</summary>
    public bool IsNotShown => IsHidden || ShownFrom != null;

    /// <summary>"2. Дроби", or just the name of the announcements topic.</summary>
    public string NumberedTitle => IsAnnouncements ? Title : $"{Number}. {Title}";

    /// <summary>"Тема 2: Дроби", or just the name of the announcements topic.</summary>
    public string FullTitle => IsAnnouncements ? Title : $"Тема {Number}: {Title}";
}

/// <summary>
/// One item as the viewer sees it. The flags after <see cref="Note"/> matter only to the course's teachers:
/// why students may not see an item although it is not hidden, and from when they will (<see cref="ShownFrom"/>, UTC).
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
    string? ClassName = null,
    bool IsCourseExam = false,
    DateTime? DueOn = null,
    DateTime? ShownFrom = null)
{
    /// <summary>Hidden, or waiting for its time (its topic may be hidden as well).</summary>
    public bool IsNotShown => IsHidden || ShownFrom != null;
}

/// <summary>
/// Where a resource, practice or exam made "in the course" goes: shown on the creation form. The owner's id picks the
/// grade scales a course exam may use.
/// </summary>
public record CourseTopicPlacement(int CourseId, string CourseTitle, int TopicId, string TopicTitle, string? CourseOwnerId = null);

/// <summary>
/// The course's own content that a deletion removes, and whether students' work (exam attempts, handed-in assignments)
/// stands in the way.
/// </summary>
public record CourseOwnContent(int Resources, int Quizzes, bool HasAttempts, int Assignments = 0);

/// <summary>Where the teacher picks content for a topic: the tabs of the picker.</summary>
public enum CourseItemSource
{
    /// <summary>Lessons of the catalog the teacher sees, and the course's own.</summary>
    Lessons,

    /// <summary>Free resources (links).</summary>
    Free,

    /// <summary>Uploaded materials.</summary>
    Uploads,

    /// <summary>The teacher's own practice quizzes and the course's.</summary>
    Quizzes,

    /// <summary>The teacher's own class exams.</summary>
    Exams
}

/// <summary>Something the teacher can add to a topic, with whether the topic already has it.</summary>
public sealed record CourseItemCandidate(CourseItemKind Kind, int Id, string Title, string Detail, string Icon, bool AlreadyAdded);
