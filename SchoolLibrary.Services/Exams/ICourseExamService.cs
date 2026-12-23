using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Exams;

/// <summary>
/// The exams of a course as its students take them: no code, no name and number to type. The student is the
/// signed-in member; the name on the attempt comes from the profile, and the attempt goes on from any device.
/// </summary>
public interface ICourseExamService
{
    /// <summary>
    /// The exam's page before starting: the exam, its course and the student's attempt, if any.
    /// Not found when the exam is not a course exam, the course is not seen, or (without an attempt) the exam is not
    /// in a visible item of a visible topic; forbidden for anyone who is not an active student of the course (the
    /// course's teachers manage the exam instead).
    /// </summary>
    Task<ServiceResult<CourseExamEntry>> GetEntryAsync(int examId, string userId);

    /// <summary>
    /// Starts the student's attempt, or returns the one they already have (unfinished or submitted). The same checks
    /// as <see cref="GetEntryAsync"/>; a new attempt also needs the exam open and the course not archived.
    /// </summary>
    Task<ServiceResult<QuizAttempt>> StartAsync(int examId, string userId);
}
