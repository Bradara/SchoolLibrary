using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.ViewModels;

/// <summary>
/// The choices on the course list and the addresses with or without each of them, so that the links keep the
/// other choices. A null scope is the default one (the controller picks it).
/// </summary>
public record CourseQuery(
    CourseScope? Scope = null,
    string? Search = null,
    int? CategoryId = null,
    int? GradeLevelId = null,
    CourseSort Sort = CourseSort.Newest)
{
    public bool HasFilters => !string.IsNullOrWhiteSpace(Search) || CategoryId != null || GradeLevelId != null;

    public CourseFilter ToFilter(CourseScope scope, int page = 1) =>
        new(scope, Search, CategoryId, GradeLevelId, Sort, page);

    /// <summary>The route values of the list page; empty choices, the default order and page 1 are left out.</summary>
    public Dictionary<string, string> ToRouteValues(int page = 1)
    {
        var values = new Dictionary<string, string>();
        if (Scope is { } scope)
        {
            values["scope"] = scope.ToString();
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            values["search"] = Search.Trim();
        }

        if (CategoryId is { } categoryId)
        {
            values["categoryId"] = categoryId.ToString(CultureInfo.InvariantCulture);
        }

        if (GradeLevelId is { } gradeLevelId)
        {
            values["gradeLevelId"] = gradeLevelId.ToString(CultureInfo.InvariantCulture);
        }

        if (Sort != CourseSort.Newest)
        {
            values["sort"] = Sort.ToString();
        }

        if (page > 1)
        {
            values["page"] = page.ToString(CultureInfo.InvariantCulture);
        }

        return values;
    }
}

/// <summary>A chosen filter shown as a pill, with the query without it (the × link).</summary>
public record CourseActiveFilter(string Label, CourseQuery Without);

/// <summary>One tab of the scope switch.</summary>
public record CourseScopeTab(CourseScope Scope, string Label, int Count);

/// <summary>The course list: the scope switch, the search, the grade chips, the subject tiles and the cards.</summary>
public class CourseIndexViewModel
{
    public PagedResult<CourseListItem> Courses { get; set; } = null!;

    /// <summary>The query with the scope actually shown (also when the address had none).</summary>
    public CourseQuery Query { get; set; } = new();

    public CourseScope Scope => Query.Scope ?? CourseScope.Shared;

    public IReadOnlyList<CourseScopeTab> Tabs { get; set; } = [];

    public IReadOnlyList<SubjectFacet> Subjects { get; set; } = [];

    public IReadOnlyList<GradeLevel> GradeLevels { get; set; } = [];

    /// <summary>All subjects, for the name of a chosen subject (also one without courses).</summary>
    public IReadOnlyList<Category> Categories { get; set; } = [];

    public bool CanCreate { get; set; }

    public bool IsSignedIn { get; set; }

    /// <summary>The tiles show while no subject is chosen and there is a subject to choose.</summary>
    public bool ShowTiles => Query.CategoryId == null && Subjects.Count > 0;

    public IReadOnlyList<CourseActiveFilter> ActiveFilters
    {
        get
        {
            var filters = new List<CourseActiveFilter>();
            if (!string.IsNullOrWhiteSpace(Query.Search))
            {
                filters.Add(new CourseActiveFilter($"„{Query.Search.Trim()}“", Query with { Search = null }));
            }

            if (Query.CategoryId is { } categoryId)
            {
                var name = categoryId == CourseFilter.NoSubject
                    ? CourseFilter.NoSubjectName
                    : Categories.FirstOrDefault(c => c.Id == categoryId)?.Name ?? "Предмет";
                filters.Add(new CourseActiveFilter(name, Query with { CategoryId = null }));
            }

            if (Query.GradeLevelId is { } gradeLevelId)
            {
                var name = GradeLevels.FirstOrDefault(g => g.Id == gradeLevelId)?.Name ?? "Клас";
                filters.Add(new CourseActiveFilter(name, Query with { GradeLevelId = null }));
            }

            return filters;
        }
    }

    /// <summary>What the empty list says, by scope.</summary>
    public string EmptyText => Query.HasFilters
        ? "Няма курсове по избраните критерии."
        : Scope switch
        {
            CourseScope.Mine => CanCreate
                ? "Все още нямате курсове. Създайте първия или разгледайте отворените курсове."
                : "Още не сте записани в курс. Учителят ще ви добави или ще ви даде код за записване.",
            CourseScope.Archive => "Няма архивирани курсове.",
            _ => "Все още няма отворени курсове."
        };
}

/// <summary>Short labels for the access levels and the viewer's place in a course.</summary>
public static class CourseLabels
{
    /// <summary>What a check mark on an item means.</summary>
    public static string Done(CourseItemKind kind) => kind switch
    {
        CourseItemKind.Quiz => "Решено",
        CourseItemKind.Exam => "Предаден",
        CourseItemKind.Assignment => "Предадено",
        _ => "Разгледано"
    };

    public static string Access(CourseAccess access) => access switch
    {
        CourseAccess.Open => "Отворен",
        CourseAccess.Public => "Публичен",
        _ => "Частен"
    };

    public static string AccessIcon(CourseAccess access) => access switch
    {
        CourseAccess.Open => "bi-door-open",
        CourseAccess.Public => "bi-globe2",
        _ => "bi-lock"
    };

    /// <summary>What each level means, for the form.</summary>
    public static string AccessHint(CourseAccess access) => access switch
    {
        CourseAccess.Open => "Вижда се от всички вписани потребители; съдържанието е за записаните, а всеки може да се запише сам.",
        CourseAccess.Public => "Всеки, и без вход, чете съдържанието и решава упражненията; вписаните могат да се запишат.",
        _ => "Само участниците, които добавите или които се запишат с кода на курса."
    };

    /// <summary>The viewer's place, or null when they are not in the course.</summary>
    public static string? Role(CourseViewerRole role) => role switch
    {
        CourseViewerRole.Owner => "Ваш курс",
        CourseViewerRole.Teacher or CourseViewerRole.TeacherAdministrator => "Учител",
        CourseViewerRole.Student => "Записан",
        CourseViewerRole.Pending => "Чака одобрение",
        _ => null
    };

    public static string Scope(CourseScope scope) => scope switch
    {
        CourseScope.Mine => "Моите",
        CourseScope.All => "Всички",
        CourseScope.Archive => "Архив",
        _ => "Отворени"
    };
}

/// <summary>A course as a card: the band takes the color and the icon of its first subject (by name).</summary>
public record CourseCardModel(CourseListItem Item, bool ShowOwner = true)
{
    public const int DescriptionLength = 220;

    private static readonly System.Text.RegularExpressions.Regex FormulaRegex = new(
        @"\$\$.+?\$\$|(?<![\\$])\$(?!\s)[^$\n]+?(?<!\s)\$|\\\(.+?\\\)|\\\[.+?\\\]",
        System.Text.RegularExpressions.RegexOptions.Singleline, TimeSpan.FromMilliseconds(200));

    public string Color => Item.Subjects.Count > 0 ? SubjectLook.Of(Item.Subjects[0]).Color : SubjectAppearance.DefaultColor;

    public string HeaderIcon => Item.Subjects.Count > 0 ? SubjectLook.Of(Item.Subjects[0]).Icon : "bi-easel2";

    /// <summary>The description as plain text (it is Markdown), cut to a few lines; null when there is none.</summary>
    public string? PlainDescription => Plain(Item.Description, DescriptionLength);

    /// <summary>A Markdown text as one plain line of at most <paramref name="length"/> characters; null when nothing is left.</summary>
    public static string? Plain(string? markdown, int length)
    {
        // A formula would show as its source ("$\frac{1}{2}$"), so it is named instead
        var text = markdown == null ? null : FormulaRegex.Replace(markdown, "[формула]");
        var plain = QuestionSummary.Of(text, TextFormat.Markdown);
        return plain.Length == 0 ? null : plain.Length <= length ? plain : plain[..length].TrimEnd() + "…";
    }

    /// <summary>"1 тема", "5 теми", "без теми".</summary>
    public string TopicCountText => Item.TopicCount switch
    {
        0 => "без теми",
        1 => "1 тема",
        var n => $"{n} теми"
    };
}

/// <summary>The settings of a course: name, description, access, license, subjects and grades.</summary>
public class CourseFormViewModel
{
    [Required(ErrorMessage = "Въведете име на курса")]
    [StringLength(Course.MaxTitleLength, ErrorMessage = "Името е най-много {1} символа")]
    [Display(Name = "Име на курса")]
    public string Title { get; set; } = string.Empty;

    [StringLength(Course.MaxDescriptionLength, ErrorMessage = "Описанието е най-много {1} символа")]
    [Display(Name = "Описание")]
    public string? Description { get; set; }

    [Display(Name = "Достъп")]
    public CourseAccess Access { get; set; } = CourseAccess.Private;

    [Display(Name = "Лиценз на съдържанието")]
    public int? LicenseId { get; set; }

    [Display(Name = "Предмети")]
    public List<int> SelectedCategoryIds { get; set; } = new();

    [Display(Name = "Класове")]
    public List<int> SelectedGradeLevelIds { get; set; } = new();

    [BindNever]
    public IReadOnlyList<Category> AllCategories { get; set; } = new List<Category>();

    [BindNever]
    public IReadOnlyList<GradeLevel> AllGradeLevels { get; set; } = new List<GradeLevel>();

    [BindNever]
    public IReadOnlyList<License> Licenses { get; set; } = new List<License>();

    public CourseInput ToInput() =>
        new(Title, Description, Access, LicenseId, SelectedCategoryIds, SelectedGradeLevelIds);
}

/// <summary>The code a student got from the teacher.</summary>
/// <summary>The confirmation before deleting a course: what goes with it.</summary>
public record CourseDeleteViewModel(CourseView Course, CourseOwnContent Own);

public class CourseEnrollViewModel
{
    [Required(ErrorMessage = "Въведете кода на курса")]
    [StringLength(30, ErrorMessage = "Кодът е твърде дълъг")]
    [Display(Name = "Код на курса")]
    public string? Code { get; set; }
}

/// <summary>A course item in a form value ("r:12", "q:5", "e:3"), so one list of checkboxes holds every kind.</summary>
public static class CourseTargetValue
{
    public static string Format(CourseItemKind kind, int id) => kind switch
    {
        CourseItemKind.Quiz => "q:" + id.ToString(CultureInfo.InvariantCulture),
        CourseItemKind.Exam => "e:" + id.ToString(CultureInfo.InvariantCulture),
        CourseItemKind.Assignment => "a:" + id.ToString(CultureInfo.InvariantCulture),
        _ => "r:" + id.ToString(CultureInfo.InvariantCulture)
    };

    /// <summary>The target, or null for anything else.</summary>
    public static CourseTarget? Parse(string? value)
    {
        if (value is not { Length: > 2 } || value[1] != ':'
            || !int.TryParse(value.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            return null;
        }

        CourseItemKind? kind = value[0] switch
        {
            'r' => CourseItemKind.Resource,
            'q' => CourseItemKind.Quiz,
            'e' => CourseItemKind.Exam,
            'a' => CourseItemKind.Assignment,
            _ => null
        };
        return kind == null ? null : new CourseTarget(kind.Value, id);
    }
}

/// <summary>One stop of a course: a topic and one of its items.</summary>
public sealed record CoursePathStop(CourseTopicView Topic, CourseItemView Item);

/// <summary>
/// The course bar on a page opened from a course (<c>?course=3&amp;courseItem=12</c>): the course and the topic, the
/// items of the topic with the current one marked, and the previous and next item of the whole course.
/// </summary>
public sealed record CoursePathBarModel(CourseView Course, CourseTopicView Topic, CourseItemView Item)
{
    public const string ViewDataKey = "CoursePath";

    /// <summary>What the student has done in the course; null for everybody else.</summary>
    public CourseCompletion? Completion { get; init; }

    /// <summary>For the course's teachers: when the students will see the item (its own time or its topic's, the later one).</summary>
    public DateTime? ShownFrom => Item.ShownFrom == null || Topic.ShownFrom > Item.ShownFrom ? Topic.ShownFrom : Item.ShownFrom;

    /// <summary>Every item the viewer sees, topic after topic.</summary>
    public IReadOnlyList<CoursePathStop> Stops => _stops ??=
        Course.Topics.SelectMany(t => t.Items.Select(i => new CoursePathStop(t, i))).ToList();

    private IReadOnlyList<CoursePathStop>? _stops;

    /// <summary>Place of the current item in the course, from 1.</summary>
    public int Position => Stops.Select((s, i) => (s, i)).First(p => p.s.Item.Id == Item.Id).i + 1;

    public int Count => Stops.Count;

    /// <summary>The nearest item before the current one that can be opened (across topics).</summary>
    public CoursePathStop? Previous => Stops.Take(Position - 1).LastOrDefault(s => s.Item.IsAvailable);

    /// <summary>The nearest item after the current one that can be opened (across topics).</summary>
    public CoursePathStop? Next => Stops.Skip(Position).FirstOrDefault(s => s.Item.IsAvailable);

    /// <summary>
    /// The bar for a page, only when the item of the address is in the course as the viewer sees it and points to
    /// what the page shows; otherwise null and the page is shown on its own.
    /// </summary>
    public static CoursePathBarModel? ForItem(CourseView? course, int? courseItemId, CourseItemKind kind, int targetId)
    {
        if (course is not { ContentVisible: true } || courseItemId is not int itemId)
        {
            return null;
        }

        foreach (var topic in course.Topics)
        {
            var item = topic.Items.FirstOrDefault(i => i.Id == itemId);
            if (item != null)
            {
                return item.IsAvailable && item.Kind == kind && item.TargetId == targetId
                    ? new CoursePathBarModel(course, topic, item)
                    : null;
            }
        }

        return null;
    }

    /// <summary>
    /// The bar for something that lives only in this course, found by what it is; null when the viewer does not see
    /// it in the course (a hidden item for a student).
    /// </summary>
    public static CoursePathBarModel? ForTarget(CourseView? course, CourseItemKind kind, int targetId)
    {
        var item = course?.Topics.SelectMany(t => t.Items).FirstOrDefault(i => i.Kind == kind && i.TargetId == targetId);
        return item == null ? null : ForItem(course, item.Id, kind, targetId);
    }

    /// <summary>
    /// The bar with what the student has done; the item it is for is now opened. The same bar for everybody else.
    /// </summary>
    public static async Task<CoursePathBarModel?> OpenedAsync(CoursePathBarModel? bar, ICourseCompletionService? completion, ResourceViewer viewer) =>
        bar == null || completion == null
            ? bar
            : bar with { Completion = await completion.OpenedAsync(bar.Course, bar.Item.Id, viewer.UserId) };

    /// <summary>Loads the course for the viewer and builds the bar (see <see cref="ForItem"/>).</summary>
    public static async Task<CoursePathBarModel?> LoadAsync(ICourseService? courses, int? courseId, int? courseItemId,
        CourseItemKind kind, int targetId, ResourceViewer viewer)
    {
        if (courses == null || courseId is not int id || id <= 0 || courseItemId is not > 0)
        {
            return null;
        }

        return ForItem(await courses.GetAsync(id, viewer), courseItemId, kind, targetId);
    }
}

/// <summary>Where a course item leads.</summary>
public static class CourseLinks
{
    /// <summary>The page of a topic; from a preview as a student it stays the same preview.</summary>
    public static string? Topic(IUrlHelper url, CourseView course, CourseTopicView topic) =>
        url.Action("Topic", "Courses", new
        {
            id = topic.Id,
            courseId = course.Id,
            preview = course.IsPreview ? "true" : null,
            group = course.PreviewGroup?.Id
        });

    /// <summary>The page where the course's teachers edit one topic.</summary>
    public static string? TopicEditor(IUrlHelper url, CourseView course, CourseTopicView topic) =>
        url.Action("EditTopic", "Courses", new { id = topic.Id, courseId = course.Id });

    /// <summary>
    /// The page of an item. A teacher goes to an exam's management page, a student to the exam entry (a course exam's own
    /// page, with no code; a class exam's code form); a resource and
    /// a practice quiz open as everywhere else, with the course in the address so the page shows the course bar.
    /// Null for an unavailable item.
    /// </summary>
    public static string? Item(IUrlHelper url, CourseView course, CourseItemView item) =>
        !item.IsAvailable ? null : item.Kind switch
        {
            CourseItemKind.Quiz => url.Action("Solve", "Quizzes", new { id = item.TargetId, course = course.Id, courseItem = item.Id }),
            CourseItemKind.Exam => course.SeesHidden
                ? url.Action("Details", "Exams", new { id = item.TargetId })
                : item.IsCourseExam
                    ? url.Action("CourseExam", "Quizzes", new { id = item.TargetId, course = course.Id, courseItem = item.Id })
                    : url.Action("Exam", "Quizzes"),
            CourseItemKind.Assignment => url.Action("Details", "Assignments", new { id = item.TargetId, course = course.Id, courseItem = item.Id }),
            _ => url.Action("Details", "Resources", new { id = item.TargetId, course = course.Id, courseItem = item.Id })
        };
}

/// <summary>The picker of one topic: the tabs, the search and the candidates of one page.</summary>
public class CoursePickViewModel
{
    public CourseView Course { get; set; } = null!;

    public CourseTopicView Topic { get; set; } = null!;

    public CourseItemSource Source { get; set; }

    public string? Search { get; set; }

    public bool SameSubject { get; set; }

    public PagedResult<CourseItemCandidate> Candidates { get; set; } = null!;

    public static string TabLabel(CourseItemSource source) => source switch
    {
        CourseItemSource.Lessons => "Уроци",
        CourseItemSource.Free => "Свободни ресурси",
        CourseItemSource.Uploads => "Качени материали",
        CourseItemSource.Quizzes => "Упражнения",
        _ => "Изпити"
    };

    public static string TabIcon(CourseItemSource source) => source switch
    {
        CourseItemSource.Lessons => "bi-mortarboard",
        CourseItemSource.Free => "bi-globe2",
        CourseItemSource.Uploads => "bi-file-earmark-arrow-up",
        CourseItemSource.Quizzes => "bi-card-checklist",
        _ => "bi-clipboard-check"
    };

    /// <summary>The route values of the picker with another tab or page; the search and the subject filter stay.</summary>
    public Dictionary<string, string> RouteValues(CourseItemSource? source = null, int page = 1)
    {
        var values = new Dictionary<string, string>
        {
            ["id"] = Topic.Id.ToString(CultureInfo.InvariantCulture),
            ["courseId"] = Course.Id.ToString(CultureInfo.InvariantCulture),
            ["source"] = (source ?? Source).ToString()
        };
        if (!string.IsNullOrWhiteSpace(Search) && source == null)
        {
            values["search"] = Search;
        }

        if (SameSubject)
        {
            values["sameSubject"] = "true";
        }

        if (page > 1)
        {
            values["page"] = page.ToString(CultureInfo.InvariantCulture);
        }

        return values;
    }
}

/// <summary>The member page: the members, the code and, for the teachers, the search for new members.</summary>
public class CourseMembersPageViewModel
{
    public CourseMembersView Members { get; set; } = null!;

    /// <summary>The search text and the role it looks for.</summary>
    public string? Search { get; set; }

    public CourseRole SearchRole { get; set; } = CourseRole.Student;

    /// <summary>The found users, or null before a search.</summary>
    public PagedResult<CourseCandidate>? Candidates { get; set; }

    /// <summary>The address a student opens to join with the code.</summary>
    public string? EnrollLink { get; set; }

    /// <summary>Whether the viewer may search for the role at all.</summary>
    public bool CanSearch(CourseRole role) =>
        role == CourseRole.Teacher ? Members.CanManageTeachers || Members.CanTransfer : Members.CanManageStudents;

    public Dictionary<string, string> RouteValues(int page)
    {
        var values = new Dictionary<string, string>
        {
            ["id"] = Members.CourseId.ToString(CultureInfo.InvariantCulture),
            ["search"] = Search ?? string.Empty,
            ["role"] = SearchRole.ToString()
        };
        if (page > 1)
        {
            values["page"] = page.ToString(CultureInfo.InvariantCulture);
        }

        return values;
    }
}

/// <summary>One topic on the course page, with its place (for the arrows) and the course's other topics.</summary>
public record CourseTopicModel(CourseView Course, CourseTopicView Topic, int Index,
    IReadOnlyDictionary<int, SchoolLibrary.Services.Quizzes.PracticeProgress>? Progress = null,
    IReadOnlyList<CourseAnnouncementView>? Announcements = null,
    IReadOnlyDictionary<int, SchoolLibrary.Services.Assignments.SubmissionState>? Submissions = null,
    IReadOnlyDictionary<int, int>? WaitingWork = null,
    bool ReadOnly = false,
    CourseCompletion? Completion = null)
{
    /// <summary>How many announcements show at once; the older ones open with a button.</summary>
    public const int ShownAnnouncements = 3;

    /// <summary>The signed-in student's progress with a practice item, or null (not practised, or not a student).</summary>
    public SchoolLibrary.Services.Quizzes.PracticeProgress? ProgressOf(CourseItemView item) =>
        item.Kind == CourseItemKind.Quiz && Progress != null && Progress.TryGetValue(item.TargetId, out var progress) && !progress.IsEmpty
            ? progress
            : null;

    /// <summary>The student's state in an assignment, or null (not started, or not a student).</summary>
    public SchoolLibrary.Services.Assignments.SubmissionState? StateOf(CourseItemView item) =>
        item.Kind == CourseItemKind.Assignment && Submissions != null && Submissions.TryGetValue(item.TargetId, out var state) ? state : null;

    /// <summary>How many works of an assignment wait for the teacher; 0 for students.</summary>
    public int WaitingOf(CourseItemView item) =>
        item.Kind == CourseItemKind.Assignment ? WaitingWork?.GetValueOrDefault(item.TargetId) ?? 0 : 0;

    /// <summary>The place has the editing buttons and the viewer may use them (the page of a topic only shows it).</summary>
    public bool Edits => MayEdit && !ReadOnly;

    public bool MayEdit => Course.CanEditContent && !Course.IsPreview;

    /// <summary>The neighbors the viewer sees, for the way on from the page of the topic.</summary>
    public CourseTopicView? Previous => Course.Topics.ElementAtOrDefault(Index - 1);

    public CourseTopicView? Next => Course.Topics.ElementAtOrDefault(Index + 1);

    /// <summary>No ordinary topic above it (the announcements stay on top).</summary>
    public bool IsFirst => Index == 0 || Course.Topics[Index - 1].IsAnnouncements;

    public bool IsLast => Index == Course.Topics.Count - 1;
}

/// <summary>An item with its topic, for the badges next to its title.</summary>
public record CourseItemModel(CourseTopicModel List, CourseItemView Item)
{
    public bool IsFirst => List.Topic.Items.Count > 0 && List.Topic.Items[0].Id == Item.Id;

    public bool IsLast => List.Topic.Items.Count > 0 && List.Topic.Items[^1].Id == Item.Id;
}

/// <summary>The form that chooses the groups of students a topic or an item is for.</summary>
/// <param name="OfTopic">For an item: the groups its topic is for; empty when it is for everybody.</param>
public record CourseGroupsModel(bool IsTopic, int CourseId, int Id, IReadOnlyList<CourseGroupView> All,
    IReadOnlyList<CourseGroupView> Chosen, IReadOnlyList<CourseGroupView> OfTopic, int TopicId)
{
    public static CourseGroupsModel For(CourseView course, CourseTopicView topic) => new(true, course.Id, topic.Id, course.Groups, topic.Groups, [], topic.Id);

    public static CourseGroupsModel For(CourseView course, CourseTopicView topic, CourseItemView item) =>
        new(false, course.Id, item.Id, course.Groups, item.Groups, topic.Groups, topic.Id);

    public string Action => IsTopic ? "SetTopicGroups" : "SetItemGroups";

    public string InputId => (IsTopic ? "topic-groups-" : "item-groups-") + Id.ToString(CultureInfo.InvariantCulture);

    public string OfTopicNames => string.Join(", ", OfTopic.Select(g => g.Name));

    public bool Has(CourseGroupView group) => Chosen.Any(g => g.Id == group.Id);
}

/// <summary>The student's progress above the topics of the course.</summary>
public record CourseResumeModel(CourseView Course, CourseCompletion Completion);

/// <summary>The form that chooses from when the students see a topic or an item.</summary>
/// <param name="CanLock">Until then the students may see the name (a topic, but not the announcements).</param>
/// <param name="IsLocked">They do.</param>
public record VisibleFromModel(bool IsTopic, int CourseId, int TopicId, int Id, bool IsHidden, DateTime? ShownFrom,
    bool CanLock = false, bool IsLocked = false)
{
    public static VisibleFromModel For(CourseView course, CourseTopicView topic) => new(true, course.Id, topic.Id, topic.Id, topic.IsHidden, topic.ShownFrom,
        !topic.IsAnnouncements, topic.IsLocked);

    public static VisibleFromModel For(CourseView course, CourseTopicView topic, CourseItemView item) => new(false, course.Id, topic.Id, item.Id, item.IsHidden, item.ShownFrom);

    public string TimeAction => IsTopic ? "SetTopicVisibleFrom" : "SetItemVisibleFrom";

    public string HiddenAction => IsTopic ? "SetTopicHidden" : "SetItemHidden";

    public string InputId => (IsTopic ? "topic-from-" : "item-from-") + Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The time as a date and time field takes it, in the server's local time.</summary>
    public string? InputValue => ShownFrom?.ToLocalTime().ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
}
