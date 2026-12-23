using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Assignments;

public class AssignmentService : IAssignmentService
{
    private const string AssignmentNotFound = "Заданието не е намерено.";
    private const string FileNotFound = "Файлът не е намерен.";
    private const string HasWorkMessage = "Има предадени решения. Заданието може само да се скрие или затвори.";

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;

    public AssignmentService(ApplicationDbContext context, IFileStorage storage)
    {
        _context = context;
        _storage = storage;
    }

    public async Task<ServiceResult<AssignmentView>> GetAsync(int id, ResourceViewer viewer)
    {
        var assignment = await _context.Assignments.AsNoTracking()
            .Include(a => a.Course)
            .Include(a => a.Files.OrderBy(f => f.Id))
            .FirstOrDefaultAsync(a => a.Id == id);
        var loaded = await CheckAsync(assignment, viewer, CourseRights.SeesHidden, allowArchived: true);
        if (!loaded.Succeeded)
        {
            return ServiceResult<AssignmentView>.Failure(loaded.Error, loaded.Message!);
        }

        // A returned work followed by a new one is no longer waiting for anyone, so only the last one counts
        var work = await _context.AssignmentSubmissions.AsNoTracking()
            .Where(s => s.AssignmentId == id && s.Status != SubmissionStatus.Draft)
            .Select(s => new { s.UserId, s.Number, s.Status })
            .ToListAsync();
        var last = work.GroupBy(s => s.UserId).Select(g => g.MaxBy(s => s.Number)!).ToList();
        var role = await CourseChecks.RoleAsync(_context, assignment!.Course, viewer);
        return ServiceResult<AssignmentView>.Success(new AssignmentView(assignment,
            CourseRights.CanEditContent(assignment.Course, role),
            last.Count,
            last.Count(s => s.Status == SubmissionStatus.Submitted)));
    }

    public async Task<ServiceResult<int>> CreateAsync(int topicId, AssignmentInput input, ResourceViewer viewer)
    {
        var placement = await CoursePlacement.FindTopicAsync(_context, topicId, viewer.UserId);
        if (!placement.Succeeded)
        {
            return ServiceResult<int>.Failure(placement.Error, placement.Message!);
        }

        var topic = placement.Value!;
        var assignment = new Assignment { CourseId = topic.CourseId, CreatedOn = DateTime.UtcNow };
        var error = await ApplyAsync(assignment, input, topic.Course.OwnerId);
        if (error == null && assignment.DueOn <= assignment.CreatedOn)
        {
            error = "Срокът вече е минал. Изберете бъдеща дата.";
        }

        if (error != null)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, error);
        }

        _context.Assignments.Add(assignment);
        await CoursePlacement.PlaceAsync(_context, topic, assignment);
        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(assignment.Id);
    }

    public async Task<ServiceResult> UpdateAsync(int id, AssignmentInput input, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(id, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var assignment = loaded.Value!;
        var given = await _context.AssignmentSubmissions.Where(s => s.AssignmentId == id).MaxAsync(s => s.Points);
        if (given > input.MaxPoints)
        {
            return ServiceResult.Failure(ServiceError.Invalid,
                $"Вече са дадени {QuizPoints.Format(given.Value)} точки — максимумът не може да е по-малък.");
        }

        var oldDue = assignment.DueOn;
        var error = await ApplyAsync(assignment, input, assignment.Course.OwnerId);
        if (error != null)
        {
            return ServiceResult.Failure(ServiceError.Invalid, error);
        }

        if (assignment.DueOn != oldDue)
        {
            var work = await _context.AssignmentSubmissions
                .Where(s => s.AssignmentId == id && s.SubmittedOn != null)
                .ToListAsync();
            foreach (var submission in work)
            {
                submission.LateBySeconds = AssignmentAccess.LateBySeconds(assignment.DueOn, submission.SubmittedOn!.Value, submission.Number);
            }
        }

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // A student replaced their work at the same moment
            _context.ChangeTracker.Clear();
            return ServiceResult.Failure(ServiceError.Conflict,
                "Ученик предаде решение в същия момент. Опитайте отново.");
        }

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetOpenAsync(int id, bool open, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(id, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        loaded.Value!.IsOpen = open;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> DeleteAsync(int id, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(id, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        if (await _context.AssignmentSubmissions.AnyAsync(s => s.AssignmentId == id && s.Status != SubmissionStatus.Draft))
        {
            return ServiceResult.Failure(ServiceError.Conflict, HasWorkMessage);
        }

        var items = await _context.CourseItems.Where(i => i.AssignmentId == id).ToListAsync();
        foreach (var item in items)
        {
            var after = await _context.CourseItems.Where(i => i.TopicId == item.TopicId && i.Order > item.Order).ToListAsync();
            after.ForEach(i => i.Order--);
        }

        _context.CourseItems.RemoveRange(items);
        var keys = await AssignmentFiles.RemoveAsync(_context, _context.Assignments.Where(a => a.Id == id));
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Handed in, or a draft started, at the same moment: the database keeps the work
            _context.ChangeTracker.Clear();
            return ServiceResult.Failure(ServiceError.Conflict,
                "Ученик работи по заданието в момента. Презаредете страницата и опитайте отново.");
        }

        await AssignmentFiles.DeleteStoredAsync(_storage, keys);
        return ServiceResult.Success();
    }

    // ---------- Attached files ----------

    public async Task<ServiceResult<int>> AddFileAsync(
        int id, UploadedFile? file, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(id, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<int>.Failure(loaded.Error, loaded.Message!);
        }

        if (await _context.AssignmentFiles.CountAsync(f => f.AssignmentId == id, cancellationToken) >= AssignmentFile.MaxPerAssignment)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid,
                $"Към заданието може да има до {AssignmentFile.MaxPerAssignment} файла.");
        }

        if (file == null || file.Length <= 0)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете PDF файл.");
        }

        var bytes = file.Length > AssignmentFile.MaxSizeBytes
            ? null
            : await AssignmentFiles.ReadAsync(file.Content, AssignmentFile.MaxSizeBytes, cancellationToken);
        if (bytes == null)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid,
                $"Файлът може да е до {AssignmentFile.MaxSizeBytes / (1024 * 1024)} МБ.");
        }

        if (!AssignmentFiles.IsPdf(bytes))
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, "Към заданието се прикачват само PDF файлове.");
        }

        var row = new AssignmentFile
        {
            AssignmentId = id,
            StorageKey = $"{AssignmentFiles.KeyPrefix}{Guid.NewGuid():N}.pdf",
            FileName = QuestionImageFiles.CleanFileName(file.FileName, ".pdf", "zadanie"),
            SizeBytes = bytes.Length,
            UploadedOn = DateTime.UtcNow
        };
        using (var content = new MemoryStream(bytes))
        {
            await _storage.SaveAsync(row.StorageKey, content, cancellationToken);
        }

        _context.AssignmentFiles.Add(row);
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // No row, so nobody would ever remove the file
            await _storage.DeleteAsync(row.StorageKey, CancellationToken.None);
            throw;
        }

        return ServiceResult<int>.Success(row.Id);
    }

    public async Task<ServiceResult> RemoveFileAsync(int fileId, ResourceViewer viewer)
    {
        var file = await _context.AssignmentFiles.Include(f => f.Assignment).ThenInclude(a => a.Course)
            .FirstOrDefaultAsync(f => f.Id == fileId);
        if (file == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, FileNotFound);
        }

        var allowed = await CheckAsync(file.Assignment, viewer, CourseRights.EditsContent, allowArchived: false);
        if (!allowed.Succeeded)
        {
            return allowed;
        }

        _context.AssignmentFiles.Remove(file);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(file.StorageKey);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<AssignmentDownload>> OpenFileAsync(
        int fileId, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        var file = await _context.AssignmentFiles.AsNoTracking()
            .Include(f => f.Assignment).ThenInclude(a => a.Course)
            .FirstOrDefaultAsync(f => f.Id == fileId, cancellationToken);
        var content = file != null && await AssignmentAccess.CanReadAsync(_context, file.Assignment, viewer)
            ? await _storage.OpenReadAsync(file.StorageKey, cancellationToken)
            : null;
        return content == null
            ? ServiceResult<AssignmentDownload>.Failure(ServiceError.NotFound, FileNotFound)
            : ServiceResult<AssignmentDownload>.Success(
                new AssignmentDownload(content, file!.FileName, AssignmentFiles.PdfContentType));
    }

    // ---------- Helpers ----------

    // Copies the checked input into the assignment; returns the error to show, or null
    private async Task<string?> ApplyAsync(Assignment assignment, AssignmentInput input, string? scaleOwnerId)
    {
        var title = ReaderText.OneLine(input.Title, Assignment.MaxTitleLength + 1);
        if (title.Length == 0)
        {
            return "Въведете заглавие на заданието.";
        }

        if (title.Length > Assignment.MaxTitleLength)
        {
            return $"Заглавието може да е до {Assignment.MaxTitleLength} знака.";
        }

        var instructions = input.Instructions?.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (instructions?.Length > Assignment.MaxInstructionsLength)
        {
            return $"Условието може да е до {Assignment.MaxInstructionsLength} знака.";
        }

        if (!input.AcceptsText && !input.AcceptsFiles)
        {
            return "Изберете какво предават учениците: текст, файлове или и двете.";
        }

        if (input.MaxPoints is < 1 or > Assignment.MaxPointsLimit)
        {
            return $"Точките са от 1 до {Assignment.MaxPointsLimit}.";
        }

        // Without a grade the method is not used. A scale already chosen stays valid after the course changes hands
        var method = input.HasGrade ? input.GradingMethod : GradingMethod.Thresholds;
        var scaleId = input.HasGrade ? GradingChoice.ScaleToStore(method, input.GradeScaleId) : null;
        if (scaleId == null || scaleId != assignment.GradeScaleId)
        {
            var error = await GradingChoice.ValidateAsync(_context, method, scaleId, scaleOwnerId);
            if (error != null)
            {
                return error;
            }
        }

        assignment.Title = title;
        assignment.Instructions = string.IsNullOrEmpty(instructions) ? null : instructions;
        assignment.DueOn = input.DueOn?.ToUniversalTime();
        assignment.AllowLate = input.AllowLate;
        assignment.AcceptsText = input.AcceptsText;
        assignment.AcceptsFiles = input.AcceptsFiles;
        assignment.MaxPoints = input.MaxPoints;
        assignment.HasGrade = input.HasGrade;
        assignment.GradingMethod = method;
        assignment.GradeScaleId = scaleId;
        return null;
    }

    private async Task<ServiceResult<Assignment>> LoadAsync(int id, ResourceViewer viewer) =>
        await CheckAsync(await _context.Assignments.Include(a => a.Course).FirstOrDefaultAsync(a => a.Id == id),
            viewer, CourseRights.EditsContent, allowArchived: false);

    private async Task<ServiceResult<Assignment>> CheckAsync(
        Assignment? assignment, ResourceViewer viewer, Func<CourseViewerRole, bool> allowed, bool allowArchived) =>
        assignment == null
            ? ServiceResult<Assignment>.Failure(ServiceError.NotFound, AssignmentNotFound)
            : await CourseChecks.CheckAsync(_context, assignment.Course, viewer, allowed, allowArchived, assignment);
}
