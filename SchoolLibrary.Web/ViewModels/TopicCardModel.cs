using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Courses;

namespace SchoolLibrary.ViewModels;

/// <summary>A topic as a card on the course page: what is in it and what waits for the viewer there.</summary>
public sealed record TopicCardModel(CourseTopicModel List)
{
    /// <summary>How many pictures of items lie on the cover.</summary>
    public const int Pictures = 3;

    public CourseTopicView Topic => List.Topic;

    /// <summary>The first items that can be opened, for the pictures on the cover.</summary>
    public IReadOnlyList<CourseItemView> Shown { get; } = List.Topic.Items.Where(i => i.IsAvailable).Take(Pictures).ToList();

    /// <summary>How many items of each kind, in the order in which the kinds first appear.</summary>
    public IReadOnlyList<(string Icon, string Label, int Count)> Kinds { get; } = List.Topic.Items
        .Where(i => i.IsAvailable)
        .GroupBy(i => (i.Icon, i.Label))
        .Select(g => (g.Key.Icon, g.Key.Label, g.Count()))
        .ToList();

    /// <summary>"Видео: 2, Упражнение: 1" for the tooltip of the card, or null for an empty topic.</summary>
    public string? KindsText => Kinds.Count == 0 ? null : string.Join(", ", Kinds.Select(k => $"{k.Label}: {k.Count}"));

    /// <summary>For the teacher: works waiting for a mark.</summary>
    public int Waiting => Topic.Items.Sum(List.WaitingOf);

    /// <summary>For the student: works the teacher returned.</summary>
    public int Returned => Topic.Items.Count(i => List.StateOf(i)?.Status == SubmissionStatus.Returned);

    /// <summary>For the student: practices and works begun and not handed in.</summary>
    public int Started => Topic.Items.Count(i => List.ProgressOf(i)?.InProgress == true || List.StateOf(i) is { HasDraft: true, Status: null });
}
