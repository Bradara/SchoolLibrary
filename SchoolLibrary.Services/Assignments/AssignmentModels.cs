using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Assignments;

/// <summary>How an assignment looks among the items of a course.</summary>
public static class AssignmentLooks
{
    public const string Icon = "bi-journal-check";
    public const string Label = "Задание";
}

/// <summary>What a teacher fills in for an assignment.</summary>
/// <param name="DueOn">The deadline; a time without a zone is the server's local time. Stored in UTC.</param>
/// <param name="GradeScaleId">A scale of the course's owner for <see cref="GradingMethod.Thresholds"/>; null is the system scale.</param>
public sealed record AssignmentInput(
    string? Title,
    string? Instructions = null,
    DateTime? DueOn = null,
    bool AllowLate = true,
    bool AcceptsText = true,
    bool AcceptsFiles = true,
    int MaxPoints = 10,
    bool HasGrade = false,
    GradingMethod GradingMethod = GradingMethod.Thresholds,
    int? GradeScaleId = null);

/// <summary>
/// An assignment for its teachers (with the course and the attached files) and how much work is in it.
/// </summary>
/// <param name="CanEdit">Whether the viewer may change it now (not an administrator, not in an archived course).</param>
/// <param name="Handed">Students who handed in at least once.</param>
/// <param name="Waiting">Students whose last work waits for the teacher.</param>
public sealed record AssignmentView(Assignment Assignment, bool CanEdit, int Handed, int Waiting)
{
    /// <summary>Handed-in work is kept, so such an assignment is only hidden or closed.</summary>
    public bool CanDelete => CanEdit && Handed == 0;
}

/// <summary>A stored file opened for sending; the caller disposes the content.</summary>
public sealed record AssignmentDownload(Stream Content, string FileName, string ContentType);
