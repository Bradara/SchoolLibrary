using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

public class CourseAnnouncementService : ICourseAnnouncementService
{
    private const string AnnouncementNotFound = "Обявлението не е намерено.";

    private readonly ApplicationDbContext _context;

    public CourseAnnouncementService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<CourseAnnouncementView>> GetForAsync(CourseView course)
    {
        // The topics are already the viewer's own: a hidden topic is there only for the teachers
        if (!course.Topics.Any(t => t.IsAnnouncements))
        {
            return Array.Empty<CourseAnnouncementView>();
        }

        return await _context.CourseAnnouncements.AsNoTracking()
            .Where(a => a.CourseId == course.Id)
            .OrderByDescending(a => a.CreatedOn).ThenByDescending(a => a.Id)
            .Select(a => new CourseAnnouncementView(a.Id, a.Text,
                a.Author == null ? null : a.Author.FirstName + " " + a.Author.LastName, a.CreatedOn, a.EditedOn))
            .ToListAsync();
    }

    public async Task<ServiceResult<int>> AddAsync(int courseId, string? text, ResourceViewer viewer)
    {
        var course = await _context.Courses.FirstOrDefaultAsync(c => c.Id == courseId);
        if (course == null)
        {
            return ServiceResult<int>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        var allowed = await CourseChecks.CheckAsync(_context, course, viewer, CourseRights.EditsContent, false, course);
        if (!allowed.Succeeded)
        {
            return ServiceResult<int>.Failure(allowed.Error, allowed.Message!);
        }

        var (clean, error) = Clean(text);
        if (error != null)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, error);
        }

        if (await _context.CourseAnnouncements.CountAsync(a => a.CourseId == courseId) >= CourseAnnouncement.MaxPerCourse)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid,
                $"Курсът може да има до {CourseAnnouncement.MaxPerCourse} обявления. Изтрийте някое старо.");
        }

        var announcement = new CourseAnnouncement
        {
            CourseId = courseId,
            Text = clean,
            AuthorId = viewer.UserId,
            CreatedOn = DateTime.UtcNow
        };
        _context.CourseAnnouncements.Add(announcement);
        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(announcement.Id);
    }

    public async Task<ServiceResult> UpdateAsync(int id, string? text, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(id, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var (clean, error) = Clean(text);
        if (error != null)
        {
            return ServiceResult.Failure(ServiceError.Invalid, error);
        }

        var announcement = loaded.Value!;
        if (announcement.Text != clean)
        {
            announcement.Text = clean;
            announcement.EditedOn = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> DeleteAsync(int id, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(id, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        _context.CourseAnnouncements.Remove(loaded.Value!);
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    private async Task<ServiceResult<CourseAnnouncement>> LoadAsync(int id, ResourceViewer viewer)
    {
        var announcement = await _context.CourseAnnouncements.Include(a => a.Course).FirstOrDefaultAsync(a => a.Id == id);
        return announcement == null
            ? ServiceResult<CourseAnnouncement>.Failure(ServiceError.NotFound, AnnouncementNotFound)
            : await CourseChecks.CheckAsync(_context, announcement.Course, viewer, CourseRights.EditsContent, false, announcement);
    }

    private static (string Text, string? Error) Clean(string? text)
    {
        var clean = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return clean.Length switch
        {
            0 => (clean, "Напишете обявлението."),
            > CourseAnnouncement.MaxTextLength => (clean, $"Обявлението може да е до {CourseAnnouncement.MaxTextLength} знака."),
            _ => (clean, null)
        };
    }
}
