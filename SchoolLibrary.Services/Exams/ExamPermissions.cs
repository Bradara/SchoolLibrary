using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Exams;

/// <summary>
/// Who may manage an exam: for a class exam, the teacher who made the class; for a course exam, the course's owner
/// and its teachers. An administrator manages every exam.
/// </summary>
public static class ExamPermissions
{
    public static bool CanManage(SchoolClass schoolClass, string? userId, bool isAdministrator)
        => isAdministrator
           || (schoolClass.OwnerId != null && !string.IsNullOrEmpty(userId) && schoolClass.OwnerId == userId);

    /// <summary>The exams the user manages (every exam for an administrator), as a query.</summary>
    public static IQueryable<ExamAssignment> ManagedBy(this IQueryable<ExamAssignment> query, string? userId, bool isAdministrator)
        => isAdministrator
            ? query
            : query.Where(e => userId != null
                && ((e.SchoolClassId != null && e.SchoolClass!.OwnerId == userId)
                    || (e.CourseId != null
                        && (e.Course!.OwnerId == userId
                            || e.Course.Members.Any(m => m.UserId == userId
                                && m.Role == CourseRole.Teacher)))));

    /// <summary>
    /// The exams a teacher may put in a lesson or a course topic: their own class exams and, inside a course (or a
    /// lesson of a course), that course's exams. Never another course's exams.
    /// </summary>
    public static IQueryable<ExamAssignment> PlaceableBy(this IQueryable<ExamAssignment> query, string? userId, int? courseId)
        => query.Where(e => userId != null
            && ((e.SchoolClassId != null && e.SchoolClass!.OwnerId == userId) || (courseId != null && e.CourseId == courseId)));

    /// <summary>Exams whose quiz title or class/course name contains the (lower-case) term.</summary>
    public static IQueryable<ExamAssignment> Matching(this IQueryable<ExamAssignment> query, string term)
        => query.Where(e => e.Quiz.Title.ToLower().Contains(term)
            || (e.SchoolClassId != null ? e.SchoolClass!.Name.ToLower().Contains(term) : e.Course!.Title.ToLower().Contains(term)));

    /// <summary>Whether the user manages the exam: the class's teacher, a teacher of the course, or an administrator.</summary>
    public static async Task<bool> CanManageAsync(ApplicationDbContext context, ExamAssignment exam, string? userId, bool isAdministrator)
        => isAdministrator
           || (exam.SchoolClass != null
               ? CanManage(exam.SchoolClass, userId, false)
               : await context.ExamAssignments.Where(e => e.Id == exam.Id).ManagedBy(userId, false).AnyAsync());
}
