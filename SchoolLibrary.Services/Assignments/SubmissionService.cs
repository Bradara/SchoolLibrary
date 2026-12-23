using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Assignments;

public class SubmissionService : ISubmissionService
{
    private const string KeyPrefix = "submissions/";
    private const string AssignmentNotFound = "Заданието не е намерено.";
    private const string FileNotFound = "Файлът не е намерен.";
    private const string OnlyStudents = "Решения предават само учениците от курса.";
    private const string ChangedMeanwhile = "Решението беше променено междувременно. Презаредете страницата и опитайте отново.";

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;

    public SubmissionService(ApplicationDbContext context, IFileStorage storage)
    {
        _context = context;
        _storage = storage;
    }

    public async Task<ServiceResult<StudentAssignmentView>> GetAsync(int assignmentId, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(assignmentId, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<StudentAssignmentView>.Failure(loaded.Error, loaded.Message!);
        }

        var assignment = loaded.Value!;
        assignment.Files = await _context.AssignmentFiles.AsNoTracking()
            .Where(f => f.AssignmentId == assignmentId)
            .OrderBy(f => f.Id)
            .ToListAsync();
        var own = await Own(assignmentId, viewer.UserId!).AsNoTracking()
            .Include(s => s.Files.OrderBy(f => f.Order).ThenBy(f => f.Id))
            .OrderBy(s => s.Number)
            .ToListAsync();
        var work = own.Where(s => s.Status != SubmissionStatus.Draft).ToList();
        return ServiceResult<StudentAssignmentView>.Success(new StudentAssignmentView(
            assignment,
            own.FirstOrDefault(s => s.Status == SubmissionStatus.Draft),
            work,
            Refusal(assignment, work.LastOrDefault(), DateTime.UtcNow)));
    }

    public async Task<IReadOnlyDictionary<int, SubmissionState>> GetStatesAsync(string userId, IReadOnlyCollection<int> assignmentIds)
    {
        if (assignmentIds.Count == 0)
        {
            return new Dictionary<int, SubmissionState>();
        }

        var rows = await _context.AssignmentSubmissions.AsNoTracking()
            .Where(s => s.UserId == userId && assignmentIds.Contains(s.AssignmentId))
            .Select(s => new { s.AssignmentId, s.Number, s.Status, s.Points, s.Assignment.MaxPoints })
            .ToListAsync();
        return rows.GroupBy(s => s.AssignmentId).ToDictionary(g => g.Key, g =>
        {
            var last = g.Where(s => s.Status != SubmissionStatus.Draft).MaxBy(s => s.Number);
            return new SubmissionState(g.Any(s => s.Status == SubmissionStatus.Draft), last?.Status, last?.Points, g.First().MaxPoints);
        });
    }

    public async Task<ServiceResult> StartAsync(int assignmentId, ResourceViewer viewer) =>
        await OpenDraftAsync(assignmentId, viewer);

    public async Task<ServiceResult<DateTime>> SaveTextAsync(int assignmentId, string? text, ResourceViewer viewer)
    {
        var opened = await OpenDraftAsync(assignmentId, viewer, assignment =>
            assignment.AcceptsText ? TextError(text) : "По това задание не се предава текст.");
        if (!opened.Succeeded)
        {
            return ServiceResult<DateTime>.Failure(opened.Error, opened.Message!);
        }

        var draft = opened.Value!.Draft;
        draft.Text = CleanText(text);
        draft.SavedOn = DateTime.UtcNow;
        return await TrySaveAsync()
            ? ServiceResult<DateTime>.Success(draft.SavedOn)
            : ServiceResult<DateTime>.Failure(ServiceError.Conflict, ChangedMeanwhile);
    }

    public async Task<ServiceResult<int>> AddFileAsync(
        int assignmentId, UploadedFile? file, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        // The file is checked before a draft is made for it
        var checkedFile = await ReadFileAsync(file, cancellationToken);
        var opened = await OpenDraftAsync(assignmentId, viewer, assignment =>
            assignment.AcceptsFiles ? checkedFile.Error : "По това задание не се предават файлове.");
        if (!opened.Succeeded)
        {
            return ServiceResult<int>.Failure(opened.Error, opened.Message!);
        }

        var draft = opened.Value!.Draft;
        var isPdf = checkedFile.ContentType == AssignmentFiles.PdfContentType;
        var sameKind = draft.Files.Count(f => f.ContentType == AssignmentFiles.PdfContentType == isPdf);
        if (sameKind >= (isPdf ? SubmissionFile.MaxPdfs : SubmissionFile.MaxPhotos))
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, isPdf
                ? "Може да се предаде само един PDF. Премахнете стария и опитайте отново."
                : $"Може да се предадат до {SubmissionFile.MaxPhotos} снимки.");
        }

        var row = new SubmissionFile
        {
            SubmissionId = draft.Id,
            Order = Math.Min(draft.Files.Count + 1, SubmissionFile.MaxPerSubmission),
            StorageKey = NewKey(checkedFile.Extension),
            FileName = QuestionImageFiles.CleanFileName(file!.FileName, checkedFile.Extension, isPdf ? "reshenie" : "snimka"),
            ContentType = checkedFile.ContentType,
            SizeBytes = checkedFile.Bytes.Length,
            UploadedOn = DateTime.UtcNow
        };
        using (var content = new MemoryStream(checkedFile.Bytes))
        {
            await _storage.SaveAsync(row.StorageKey, content, cancellationToken);
        }

        _context.SubmissionFiles.Add(row);
        draft.SavedOn = row.UploadedOn;
        try
        {
            if (await TrySaveAsync())
            {
                return ServiceResult<int>.Success(row.Id);
            }
        }
        catch
        {
            await _storage.DeleteAsync(row.StorageKey, CancellationToken.None);
            throw;
        }

        await _storage.DeleteAsync(row.StorageKey, CancellationToken.None);
        return ServiceResult<int>.Failure(ServiceError.Conflict, ChangedMeanwhile);
    }

    public async Task<ServiceResult> RemoveFileAsync(int fileId, ResourceViewer viewer)
    {
        var file = await _context.SubmissionFiles
            .Include(f => f.Submission).ThenInclude(s => s.Files)
            .FirstOrDefaultAsync(f => f.Id == fileId && f.Submission.UserId == viewer.UserId);
        if (file == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, FileNotFound);
        }

        var draft = file.Submission;
        if (draft.Status != SubmissionStatus.Draft)
        {
            return ServiceResult.Failure(ServiceError.Conflict, "Предаденото решение не се променя.");
        }

        var order = 1;
        foreach (var other in draft.Files.Where(f => f.Id != fileId).OrderBy(f => f.Order).ThenBy(f => f.Id).ToList())
        {
            other.Order = order++;
        }

        _context.SubmissionFiles.Remove(file);
        draft.SavedOn = DateTime.UtcNow;
        if (!await TrySaveAsync())
        {
            return ServiceResult.Failure(ServiceError.Conflict, ChangedMeanwhile);
        }

        await _storage.DeleteAsync(file.StorageKey);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> DiscardDraftAsync(int assignmentId, ResourceViewer viewer)
    {
        var draft = viewer.UserId == null ? null : await DraftAsync(assignmentId, viewer.UserId);
        if (draft == null)
        {
            return ServiceResult.Success();
        }

        var keys = draft.Files.Select(f => f.StorageKey).ToList();
        _context.AssignmentSubmissions.Remove(draft);
        if (!await TrySaveAsync())
        {
            return ServiceResult.Failure(ServiceError.Conflict, ChangedMeanwhile);
        }

        await AssignmentFiles.DeleteStoredAsync(_storage, keys);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SubmitAsync(int assignmentId, string? text, ResourceViewer viewer)
    {
        var opened = await OpenDraftAsync(assignmentId, viewer, assignment => assignment.AcceptsText ? TextError(text) : null);
        if (!opened.Succeeded)
        {
            return opened;
        }

        var (assignment, draft, last) = opened.Value!;
        if (text != null && assignment.AcceptsText)
        {
            draft.Text = CleanText(text);
        }

        var now = DateTime.UtcNow;
        draft.SavedOn = now;
        if (!(assignment.AcceptsText && draft.Text != null) && !(assignment.AcceptsFiles && draft.Files.Count > 0))
        {
            // The emptied text is kept too: the draft is what the student sees
            await TrySaveAsync();
            return ServiceResult.Failure(ServiceError.Invalid, (assignment.AcceptsText, assignment.AcceptsFiles) switch
            {
                (true, true) => "Напишете решение или добавете файл, преди да предадете.",
                (true, false) => "Напишете решение, преди да предадете.",
                _ => "Добавете файл, преди да предадете."
            });
        }

        IReadOnlyList<string> replacedKeys = [];
        if (last is { Status: SubmissionStatus.Submitted })
        {
            // Not looked at yet, so the new work takes its place and its number. If the teacher grades it at this
            // very moment, its status no longer matches and nothing is saved
            replacedKeys = last.Files.Select(f => f.StorageKey).ToList();
            draft.Number = last.Number;
            _context.AssignmentSubmissions.Remove(last);
        }

        draft.Status = SubmissionStatus.Submitted;
        draft.SubmittedOn = now;
        draft.LateBySeconds = AssignmentAccess.LateBySeconds(assignment.DueOn, now, draft.Number);
        if (!await TrySaveAsync())
        {
            return ServiceResult.Failure(ServiceError.Conflict, ChangedMeanwhile);
        }

        await AssignmentFiles.DeleteStoredAsync(_storage, replacedKeys);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<AssignmentDownload>> OpenFileAsync(
        int fileId, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        var file = await _context.SubmissionFiles.AsNoTracking()
            .Include(f => f.Submission).ThenInclude(s => s.Assignment).ThenInclude(a => a.Course)
            .FirstOrDefaultAsync(f => f.Id == fileId, cancellationToken);
        var content = file != null && await MayOpenAsync(file.Submission, viewer)
            ? await _storage.OpenReadAsync(file.StorageKey, cancellationToken)
            : null;
        return content == null
            ? ServiceResult<AssignmentDownload>.Failure(ServiceError.NotFound, FileNotFound)
            : ServiceResult<AssignmentDownload>.Success(new AssignmentDownload(content, file!.FileName, file.ContentType));
    }

    // ---------- Rules ----------

    // A draft is the student's own until it is handed in
    private async Task<bool> MayOpenAsync(AssignmentSubmission work, ResourceViewer viewer) =>
        (viewer.UserId != null && work.UserId == viewer.UserId)
        || (work.Status != SubmissionStatus.Draft
            && CourseRights.SeesHidden(await CourseChecks.RoleAsync(_context, work.Assignment.Course, viewer)));

    // Why the student cannot work on the assignment now, or null. The teacher asked for returned work to be
    // corrected, so the deadline does not stop that
    private static string? Refusal(Assignment assignment, AssignmentSubmission? last, DateTime now)
    {
        if (assignment.Course.ArchivedOn != null)
        {
            return "Курсът е архивиран и не приема решения.";
        }

        if (!assignment.IsOpen)
        {
            return "Заданието е затворено и не приема решения.";
        }

        var isPast = assignment.DueOn < now;
        return last?.Status switch
        {
            SubmissionStatus.Graded => "Решението вече е оценено.",
            SubmissionStatus.Submitted when isPast => "Срокът мина и предаденото решение вече не може да се смени.",
            null when isPast && !assignment.AllowLate => "Срокът за предаване мина.",
            _ => null
        };
    }

    // ---------- Helpers ----------

    private sealed record OpenDraft(Assignment Assignment, AssignmentSubmission Draft, AssignmentSubmission? Last);

    private IQueryable<AssignmentSubmission> Own(int assignmentId, string userId) =>
        _context.AssignmentSubmissions.Where(s => s.AssignmentId == assignmentId && s.UserId == userId);

    private Task<AssignmentSubmission?> DraftAsync(int assignmentId, string userId) =>
        Own(assignmentId, userId).Include(s => s.Files).FirstOrDefaultAsync(s => s.Status == SubmissionStatus.Draft);

    // The assignment, untracked with its course, for an active student who may read it
    private async Task<ServiceResult<Assignment>> LoadAsync(int assignmentId, ResourceViewer viewer)
    {
        var assignment = await _context.Assignments.AsNoTracking()
            .Include(a => a.Course)
            .FirstOrDefaultAsync(a => a.Id == assignmentId);
        if (assignment == null || !await AssignmentAccess.CanReadAsync(_context, assignment, viewer))
        {
            return ServiceResult<Assignment>.Failure(ServiceError.NotFound, AssignmentNotFound);
        }

        return await CourseChecks.RoleAsync(_context, assignment.Course, viewer) == CourseViewerRole.Student
            ? ServiceResult<Assignment>.Success(assignment)
            : ServiceResult<Assignment>.Failure(ServiceError.Forbidden, OnlyStudents);
    }

    // The student's draft, made now when there is none. inputError checks what is about to go into it first, so a
    // refused input leaves no empty draft
    private async Task<ServiceResult<OpenDraft>> OpenDraftAsync(
        int assignmentId, ResourceViewer viewer, Func<Assignment, string?>? inputError = null)
    {
        var loaded = await LoadAsync(assignmentId, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<OpenDraft>.Failure(loaded.Error, loaded.Message!);
        }

        var assignment = loaded.Value!;
        var userId = viewer.UserId!;
        var last = await Own(assignmentId, userId)
            .Include(s => s.Files)
            .Where(s => s.Status != SubmissionStatus.Draft)
            .OrderByDescending(s => s.Number)
            .FirstOrDefaultAsync();
        if (Refusal(assignment, last, DateTime.UtcNow) is { } refusal)
        {
            return ServiceResult<OpenDraft>.Failure(ServiceError.Conflict, refusal);
        }

        if (inputError?.Invoke(assignment) is { } error)
        {
            return ServiceResult<OpenDraft>.Failure(ServiceError.Invalid, error);
        }

        var draft = await DraftAsync(assignmentId, userId) ?? await NewDraftAsync(assignmentId, userId, last);
        return draft == null
            ? ServiceResult<OpenDraft>.Failure(ServiceError.Conflict, ChangedMeanwhile)
            : ServiceResult<OpenDraft>.Success(new OpenDraft(assignment, draft, last));
    }

    // Starts from a copy of the last work. The files are copied too: each row owns its stored file, so replacing
    // or removing one never touches the other
    private async Task<AssignmentSubmission?> NewDraftAsync(int assignmentId, string userId, AssignmentSubmission? last)
    {
        var draft = new AssignmentSubmission
        {
            AssignmentId = assignmentId,
            UserId = userId,
            Number = (last?.Number ?? 0) + 1,
            Text = last?.Text,
            SavedOn = DateTime.UtcNow
        };
        var keys = new List<string>();
        try
        {
            foreach (var file in (last?.Files ?? []).OrderBy(f => f.Order).ThenBy(f => f.Id))
            {
                await using var content = await _storage.OpenReadAsync(file.StorageKey);
                if (content == null)
                {
                    continue;
                }

                // Buffered: the cloud storage reads from the network and needs a stream of known length to write
                using var buffer = new MemoryStream();
                await content.CopyToAsync(buffer);
                buffer.Position = 0;
                var key = NewKey(Path.GetExtension(file.StorageKey));
                keys.Add(key);
                await _storage.SaveAsync(key, buffer);
                draft.Files.Add(new SubmissionFile
                {
                    Order = draft.Files.Count + 1,
                    StorageKey = key,
                    FileName = file.FileName,
                    ContentType = file.ContentType,
                    SizeBytes = file.SizeBytes,
                    UploadedOn = file.UploadedOn
                });
            }

            _context.AssignmentSubmissions.Add(draft);
            await _context.SaveChangesAsync();
            return draft;
        }
        catch (DbUpdateException)
        {
            // Another request (saving the text while a file uploads) made the draft first: use that one
            foreach (var file in draft.Files.ToList())
            {
                _context.Entry(file).State = EntityState.Detached;
            }

            _context.Entry(draft).State = EntityState.Detached;
            await AssignmentFiles.DeleteStoredAsync(_storage, keys);
            return await DraftAsync(assignmentId, userId);
        }
        catch
        {
            await AssignmentFiles.DeleteStoredAsync(_storage, keys);
            throw;
        }
    }

    // False when the row was handed in, graded or removed by another request; nothing is saved then
    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException)
        {
            _context.ChangeTracker.Clear();
            return false;
        }
    }

    private static string NewKey(string extension) => $"{KeyPrefix}{Guid.NewGuid():N}{extension}";

    // Leading spaces mean something in Markdown (a code block), so only the end is trimmed
    private static string? CleanText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();

    private static string? TextError(string? text) =>
        CleanText(text)?.Length > AssignmentSubmission.MaxTextLength
            ? $"Текстът може да е до {AssignmentSubmission.MaxTextLength} знака."
            : null;

    private sealed record CheckedFile(byte[] Bytes, string ContentType, string Extension, string? Error);

    private static async Task<CheckedFile> ReadFileAsync(UploadedFile? file, CancellationToken cancellationToken)
    {
        if (file == null || file.Length <= 0)
        {
            return Refused("Изберете файл.");
        }

        var bytes = file.Length > SubmissionFile.MaxSizeBytes
            ? null
            : await AssignmentFiles.ReadAsync(file.Content, SubmissionFile.MaxSizeBytes, cancellationToken);
        if (bytes == null)
        {
            return Refused($"Файлът може да е до {SubmissionFile.MaxSizeBytes / (1024 * 1024)} МБ.");
        }

        if (AssignmentFiles.IsPdf(bytes))
        {
            return new CheckedFile(bytes, AssignmentFiles.PdfContentType, ".pdf", null);
        }

        return QuestionImageFiles.DetectType(bytes) is { ContentType: not "image/gif" } type
            ? new CheckedFile(bytes, type.ContentType, type.Extension, null)
            : Refused("Приемат се PDF и снимки във формат JPEG, PNG или WebP.");

        static CheckedFile Refused(string error) => new([], string.Empty, string.Empty, error);
    }
}
