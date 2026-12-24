using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

public class CourseGradebookService : ICourseGradebookService
{
    private const string TeachersOnly = "Дневникът се вижда само от учителите на курса.";
    private static readonly StringComparer BulgarianNames = StringComparer.Create(new CultureInfo("bg-BG"), true);

    private readonly ApplicationDbContext _context;

    public CourseGradebookService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ServiceResult<CourseGradebook>> GetAsync(int courseId, ResourceViewer viewer)
    {
        var course = await _context.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == courseId);
        var role = course == null ? CourseViewerRole.None : await CourseChecks.RoleAsync(_context, course, viewer);
        if (!CourseRights.CanSeeCourse(role))
        {
            return ServiceResult<CourseGradebook>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (!CourseRights.SeesMembers(role))
        {
            return ServiceResult<CourseGradebook>.Failure(ServiceError.Forbidden, TeachersOnly);
        }

        // Every query below returns flat rows: nothing multiplies with the number of questions or texts
        var columns = await CourseWorks.PlacesAsync(_context, courseId);
        var works = await CourseWorks.WorksAsync(_context, courseId);
        var members = await _context.CourseMembers.AsNoTracking()
            .Where(m => m.CourseId == courseId && m.Role == CourseRole.Student && m.Status == CourseMemberStatus.Active)
            .Select(m => new Student(m.UserId, m.User.FirstName + " " + m.User.LastName, m.GroupId))
            .ToListAsync();
        var memberIds = members.Select(m => m.UserId).ToHashSet();
        var leftIds = works.Where(w => w.State != GradebookState.InProgress && !memberIds.Contains(w.UserId))
            .Select(w => w.UserId).Distinct().ToList();
        var left = await _context.Users.AsNoTracking()
            .Where(u => leftIds.Contains(u.Id))
            .Select(u => new Student(u.Id, u.FirstName + " " + u.LastName, null))
            .ToListAsync();
        var groups = (await _context.CourseGroups.AsNoTracking()
                .Where(g => g.CourseId == courseId)
                .Select(g => new CourseGroupView(g.Id, g.Name, g.Members.Count(m => m.Status == CourseMemberStatus.Active)))
                .ToListAsync())
            .OrderBy(g => g.Name, BulgarianNames).ToList();

        var now = DateTime.UtcNow;
        var held = works.Where(w => w.Kind == GradebookColumnKind.Exam && w.State != GradebookState.InProgress)
            .Select(w => w.ColumnId).ToHashSet();
        var byPlace = works.ToDictionary(w => (w.UserId, w.Kind, w.ColumnId));
        var rows = ByName(members).Select(s => Row(s, true)).Concat(ByName(left).Select(s => Row(s, false))).ToList();

        return ServiceResult<CourseGradebook>.Success(new CourseGradebook(
            course!, CourseGradebook.Summed(columns.Select(c => c.Column).ToList(), rows), rows, groups));

        GradebookRow Row(Student student, bool isMember)
        {
            var cells = columns.Select(c =>
            {
                var work = byPlace.GetValueOrDefault((student.UserId, c.Column.Kind, c.Column.Id));
                return work == null && !CourseVisibility.Includes(c.Groups, student.GroupId)
                    ? new GradebookCell(GradebookState.NotForStudent)
                    : CourseWorks.Cell(c, work, held, now);
            }).ToList();
            return new GradebookRow(student.UserId, student.Name, isMember, cells, GradebookRow.AverageOf(cells),
                groups.FirstOrDefault(g => g.Id == student.GroupId));
        }
    }

    private sealed record Student(string UserId, string Name, int? GroupId);

    private static IEnumerable<Student> ByName(IEnumerable<Student> students) =>
        students.OrderBy(s => s.Name, BulgarianNames).ThenBy(s => s.UserId, StringComparer.Ordinal);
}
