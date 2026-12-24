using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// Members and enrollment. The owner is not a member row: they cannot be removed and cannot leave. Teachers of
/// the course manage the students and the code; only the owner adds and removes teachers.
/// </summary>
public class CourseMembershipService : ICourseMembershipService
{
    /// <summary>Longer than an exam code (6), so the two are not mixed up.</summary>
    public const int CodeLength = 8;

    public const int CandidatePageSize = 10;
    public const int MinSearchLength = 2;
    public const int MaxAddAtOnce = 100;

    private const string NotMember = "Потребителят не е член на курса.";

    private static readonly StringComparer BulgarianNames = StringComparer.Create(new CultureInfo("bg-BG"), true);

    private readonly ApplicationDbContext _context;

    public CourseMembershipService(ApplicationDbContext context)
    {
        _context = context;
    }

    // ---------- The list ----------

    public async Task<ServiceResult<CourseMembersView>> GetMembersAsync(int courseId, ResourceViewer viewer)
    {
        var course = await _context.Courses.AsNoTracking().Include(c => c.Owner).FirstOrDefaultAsync(c => c.Id == courseId);
        if (course == null)
        {
            return ServiceResult<CourseMembersView>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        var role = await CourseChecks.RoleAsync(_context, course, viewer);
        if (!CourseRights.CanSeeCourse(role))
        {
            return ServiceResult<CourseMembersView>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (!CourseRights.SeesMembers(role))
        {
            return ServiceResult<CourseMembersView>.Failure(ServiceError.Forbidden, "Списъкът с участниците се вижда само от учителите на курса.");
        }

        var members = await _context.CourseMembers
            .AsNoTracking()
            .Where(m => m.CourseId == courseId)
            .Select(m => new CourseMemberView(m.UserId, m.User.FirstName + " " + m.User.LastName, m.User.Email, m.Role, m.Status, m.JoinedOn, m.GroupId))
            .ToListAsync();
        members = members.OrderBy(m => m.FullName, BulgarianNames).ThenBy(m => m.UserId, StringComparer.Ordinal).ToList();

        var groups = await _context.CourseGroups.AsNoTracking()
            .Where(g => g.CourseId == courseId)
            .Select(g => new CourseGroupView(g.Id, g.Name, g.Members.Count))
            .ToListAsync();

        var open = course.ArchivedOn == null;
        return ServiceResult<CourseMembersView>.Success(new CourseMembersView(
            course.Id,
            course.Title,
            role,
            course.OwnerId,
            course.Owner?.FullName,
            course.EnrollCode,
            course.RequireApproval,
            !open,
            open && CourseRights.ManagesStudents(role),
            open && CourseRights.ManagesTeachers(role),
            viewer.IsAdministrator,
            members.Where(m => m.Role == CourseRole.Teacher).ToList(),
            members.Where(m => m.Role == CourseRole.Student && m.Status == CourseMemberStatus.Active).ToList(),
            members.Where(m => m.Status == CourseMemberStatus.Pending).ToList(),
            groups.OrderBy(g => g.Name, BulgarianNames).ToList()));
    }

    public async Task<ServiceResult<PagedResult<CourseCandidate>>> FindCandidatesAsync(
        int courseId, string? text, CourseRole role, int page, ResourceViewer viewer)
    {
        if (!Enum.IsDefined(role))
        {
            return ServiceResult<PagedResult<CourseCandidate>>.Failure(ServiceError.Invalid, "Непозната роля в курса.");
        }

        // An administrator searches teachers only to give the course to one of them
        var loaded = await LoadCourseAsync(courseId, viewer,
            r => Manages(role)(r) || (role == CourseRole.Teacher && viewer.IsAdministrator), allowArchived: viewer.IsAdministrator);
        if (!loaded.Succeeded)
        {
            return ServiceResult<PagedResult<CourseCandidate>>.Failure(loaded.Error, loaded.Message!);
        }

        var search = (text ?? string.Empty).Trim().ToLower();
        if (search.Length < MinSearchLength)
        {
            return ServiceResult<PagedResult<CourseCandidate>>.Success(
                new PagedResult<CourseCandidate>(Array.Empty<CourseCandidate>(), 0, 1, CandidatePageSize));
        }

        var course = loaded.Value!;
        var teacherIds = TeacherIds();
        var query = _context.Users.AsNoTracking()
            .Where(u => u.Id != course.OwnerId
                && !_context.CourseMembers.Any(m => m.CourseId == courseId && m.UserId == u.Id
                    // a student or a pending one can still become a teacher of the course
                    && (role == CourseRole.Student || m.Role == CourseRole.Teacher))
                && ((u.FirstName + " " + u.LastName).ToLower().Contains(search)
                    || (u.LastName + " " + u.FirstName).ToLower().Contains(search)
                    || (u.Email != null && u.Email.ToLower().Contains(search))));
        if (role == CourseRole.Teacher)
        {
            query = query.Where(u => teacherIds.Contains(u.Id));
        }

        var total = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)CandidatePageSize));
        var current = Math.Clamp(page, 1, totalPages);
        var users = await query
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName).ThenBy(u => u.Id)
            .Skip((current - 1) * CandidatePageSize)
            .Take(CandidatePageSize)
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, IsTeacher = teacherIds.Contains(u.Id) })
            .ToListAsync();

        var items = users.Select(u => new CourseCandidate(u.Id, u.FirstName + " " + u.LastName, u.Email, u.IsTeacher)).ToList();
        return ServiceResult<PagedResult<CourseCandidate>>.Success(
            new PagedResult<CourseCandidate>(items, total, current, CandidatePageSize));
    }

    // ---------- Changes by the teachers ----------

    public async Task<ServiceResult<int>> AddMembersAsync(int courseId, IEnumerable<string> userIds, CourseRole role, ResourceViewer viewer)
    {
        if (!Enum.IsDefined(role))
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, "Непозната роля в курса.");
        }

        var loaded = await LoadCourseAsync(courseId, viewer, Manages(role));
        if (!loaded.Succeeded)
        {
            return ServiceResult<int>.Failure(loaded.Error, loaded.Message!);
        }

        var course = loaded.Value!;
        var ids = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете поне един потребител.");
        }

        if (ids.Count > MaxAddAtOnce)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, $"Наведнъж могат да се добавят до {MaxAddAtOnce} души.");
        }

        var found = await _context.Users.CountAsync(u => ids.Contains(u.Id));
        if (found != ids.Count)
        {
            return ServiceResult<int>.Failure(ServiceError.NotFound, "Потребителят не е намерен.");
        }

        if (role == CourseRole.Teacher && await TeacherIds().CountAsync(id => ids.Contains(id)) != ids.Count)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, "Учител в курса може да бъде само акаунт с роля „Учител“.");
        }

        var existing = await _context.CourseMembers
            .Where(m => m.CourseId == courseId && ids.Contains(m.UserId))
            .ToDictionaryAsync(m => m.UserId, StringComparer.Ordinal);
        var now = DateTime.UtcNow;
        var added = 0;
        foreach (var id in ids)
        {
            if (id == course.OwnerId)
            {
                continue;
            }

            if (existing.TryGetValue(id, out var member))
            {
                // A pending request is approved; a student becomes a teacher; a teacher is never made a student here
                var changes = member.Status == CourseMemberStatus.Pending
                    || (role == CourseRole.Teacher && member.Role == CourseRole.Student);
                if (changes)
                {
                    member.Status = CourseMemberStatus.Active;
                    if (role == CourseRole.Teacher)
                    {
                        // The groups are for the students
                        member.Role = CourseRole.Teacher;
                        member.GroupId = null;
                    }

                    added++;
                }

                continue;
            }

            _context.CourseMembers.Add(new CourseMember
            {
                CourseId = courseId,
                UserId = id,
                Role = role,
                Status = CourseMemberStatus.Active,
                JoinedOn = now
            });
            added++;
        }

        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(added);
    }

    public async Task<ServiceResult> RemoveMemberAsync(int courseId, string userId, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.ManagesStudents);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var course = loaded.Value!;
        if (userId == course.OwnerId)
        {
            return ServiceResult.Failure(ServiceError.Conflict, "Създателят на курса не може да бъде премахнат.");
        }

        var member = await _context.CourseMembers.FirstOrDefaultAsync(m => m.CourseId == courseId && m.UserId == userId);
        if (member == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, NotMember);
        }

        if (member.Role == CourseRole.Teacher
            && !CourseRights.ManagesTeachers(await CourseChecks.RoleAsync(_context, course, viewer)))
        {
            return ServiceResult.Failure(ServiceError.Forbidden, "Само създателят на курса може да премахва учители.");
        }

        _context.CourseMembers.Remove(member);
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<int>> ApproveAsync(int courseId, IEnumerable<string> userIds, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.ManagesStudents);
        if (!loaded.Succeeded)
        {
            return ServiceResult<int>.Failure(loaded.Error, loaded.Message!);
        }

        var ids = userIds.Distinct(StringComparer.Ordinal).ToList();
        var pending = await _context.CourseMembers
            .Where(m => m.CourseId == courseId && m.Status == CourseMemberStatus.Pending && ids.Contains(m.UserId))
            .ToListAsync();
        foreach (var member in pending)
        {
            member.Status = CourseMemberStatus.Active;
        }

        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(pending.Count);
    }

    public async Task<ServiceResult<string?>> SetCodeAsync(int courseId, bool enabled, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.ManagesStudents);
        if (!loaded.Succeeded)
        {
            return ServiceResult<string?>.Failure(loaded.Error, loaded.Message!);
        }

        var course = loaded.Value!;
        course.EnrollCode = enabled ? await GenerateCodeAsync() : null;
        await _context.SaveChangesAsync();
        return ServiceResult<string?>.Success(course.EnrollCode);
    }

    public async Task<ServiceResult> SetRequireApprovalAsync(int courseId, bool requireApproval, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.ManagesStudents);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        // Those already waiting keep waiting: a teacher lets them in
        loaded.Value!.RequireApproval = requireApproval;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    // ---------- Joining and leaving ----------

    public async Task<ServiceResult<CourseJoinResult>> JoinByCodeAsync(string? code, ResourceViewer viewer)
    {
        if (viewer.UserId == null)
        {
            return ServiceResult<CourseJoinResult>.Failure(ServiceError.Forbidden, "Влезте в профила си, за да се запишете в курс.");
        }

        var clean = NormalizeCode(code);
        if (clean.Length == 0)
        {
            return ServiceResult<CourseJoinResult>.Failure(ServiceError.Invalid, "Въведете кода на курса.");
        }

        var course = clean.Length > Course.MaxEnrollCodeLength
            ? null
            : await _context.Courses.FirstOrDefaultAsync(c => c.EnrollCode == clean);
        if (course == null || (course.IsHiddenByAdmin && course.OwnerId != viewer.UserId && !viewer.IsAdministrator))
        {
            return ServiceResult<CourseJoinResult>.Failure(ServiceError.NotFound, "Няма курс с този код.");
        }

        return await JoinCoreAsync(course, viewer, course.RequireApproval);
    }

    public async Task<ServiceResult<CourseJoinResult>> JoinAsync(int courseId, ResourceViewer viewer)
    {
        if (viewer.UserId == null)
        {
            return ServiceResult<CourseJoinResult>.Failure(ServiceError.Forbidden, "Влезте в профила си, за да се запишете в курс.");
        }

        var course = await _context.Courses.FirstOrDefaultAsync(c => c.Id == courseId);
        var role = course == null ? CourseViewerRole.None : await CourseChecks.RoleAsync(_context, course, viewer);
        if (course == null || !CourseRights.CanSeeCourse(role))
        {
            return ServiceResult<CourseJoinResult>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (role != CourseViewerRole.Visitor)
        {
            // Already in it (or an administrator, who sees it anyway)
            return ServiceResult<CourseJoinResult>.Success(new CourseJoinResult(course.Id, role == CourseViewerRole.Pending));
        }

        return CourseRights.CanJoinFreely(course, role)
            ? await JoinCoreAsync(course, viewer, requireApproval: false)
            : ServiceResult<CourseJoinResult>.Failure(ServiceError.Conflict, "Курсът е архивиран и не приема нови участници.");
    }

    public async Task<ServiceResult> LeaveAsync(int courseId, ResourceViewer viewer)
    {
        var member = viewer.UserId == null
            ? null
            : await _context.CourseMembers.FirstOrDefaultAsync(m => m.CourseId == courseId && m.UserId == viewer.UserId);
        if (member == null)
        {
            var owns = viewer.UserId != null && await _context.Courses.AnyAsync(c => c.Id == courseId && c.OwnerId == viewer.UserId);
            return owns
                ? ServiceResult.Failure(ServiceError.Conflict, "Създателят не може да напусне курса — архивирайте го или помолете администратор да го прехвърли.")
                : ServiceResult.Failure(ServiceError.NotFound, "Не сте записани в този курс.");
        }

        _context.CourseMembers.Remove(member);
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> TransferAsync(int courseId, string newOwnerId, ResourceViewer viewer)
    {
        if (!viewer.IsAdministrator)
        {
            return ServiceResult.Failure(ServiceError.Forbidden, "Само администратор може да прехвърля курсове.");
        }

        var course = await _context.Courses.FirstOrDefaultAsync(c => c.Id == courseId);
        if (course == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (course.OwnerId == newOwnerId)
        {
            return ServiceResult.Success();
        }

        if (!await _context.Users.AnyAsync(u => u.Id == newOwnerId))
        {
            return ServiceResult.Failure(ServiceError.NotFound, "Потребителят не е намерен.");
        }

        if (!await TeacherIds().AnyAsync(id => id == newOwnerId))
        {
            return ServiceResult.Failure(ServiceError.Invalid, "Курсът може да се прехвърли само на акаунт с роля „Учител“.");
        }

        var newOwnerRow = await _context.CourseMembers.FirstOrDefaultAsync(m => m.CourseId == courseId && m.UserId == newOwnerId);
        if (newOwnerRow != null)
        {
            _context.CourseMembers.Remove(newOwnerRow);
        }

        var previous = course.OwnerId;
        if (previous != null && await _context.Users.AnyAsync(u => u.Id == previous))
        {
            _context.CourseMembers.Add(new CourseMember
            {
                CourseId = courseId,
                UserId = previous,
                Role = CourseRole.Teacher,
                Status = CourseMemberStatus.Active,
                JoinedOn = DateTime.UtcNow
            });
        }

        course.OwnerId = newOwnerId;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    // ---------- Helpers ----------

    /// <summary>Upper case, without spaces and dashes: a code is read aloud and typed by hand.</summary>
    public static string NormalizeCode(string? code) =>
        new((code ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '-').Select(char.ToUpperInvariant).ToArray());

    private async Task<ServiceResult<CourseJoinResult>> JoinCoreAsync(Course course, ResourceViewer viewer, bool requireApproval)
    {
        var userId = viewer.UserId!;
        if (course.OwnerId == userId || viewer.IsAdministrator)
        {
            return ServiceResult<CourseJoinResult>.Success(new CourseJoinResult(course.Id, false));
        }

        var existing = await _context.CourseMembers.AsNoTracking().FirstOrDefaultAsync(m => m.CourseId == course.Id && m.UserId == userId);
        if (existing != null)
        {
            return ServiceResult<CourseJoinResult>.Success(new CourseJoinResult(course.Id, existing.Status == CourseMemberStatus.Pending));
        }

        if (course.ArchivedOn != null)
        {
            return ServiceResult<CourseJoinResult>.Failure(ServiceError.Conflict, "Курсът е архивиран и не приема нови участници.");
        }

        var member = new CourseMember
        {
            CourseId = course.Id,
            UserId = userId,
            Role = CourseRole.Student,
            Status = requireApproval ? CourseMemberStatus.Pending : CourseMemberStatus.Active,
            JoinedOn = DateTime.UtcNow
        };
        _context.CourseMembers.Add(member);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // The same student pressed twice: the unique index kept one row
            _context.Entry(member).State = EntityState.Detached;
            var saved = await _context.CourseMembers.AsNoTracking().FirstOrDefaultAsync(m => m.CourseId == course.Id && m.UserId == userId);
            if (saved == null)
            {
                throw;
            }

            return ServiceResult<CourseJoinResult>.Success(new CourseJoinResult(course.Id, saved.Status == CourseMemberStatus.Pending));
        }

        return ServiceResult<CourseJoinResult>.Success(new CourseJoinResult(course.Id, member.Status == CourseMemberStatus.Pending));
    }

    private async Task<string> GenerateCodeAsync()
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var code = QuizCode.Generate(CodeLength);
            if (!await _context.Courses.AnyAsync(c => c.EnrollCode == code))
            {
                return code;
            }
        }

        throw new InvalidOperationException("Could not generate a unique course code.");
    }

    private static Func<CourseViewerRole, bool> Manages(CourseRole role) =>
        role == CourseRole.Teacher ? CourseRights.ManagesTeachers : CourseRights.ManagesStudents;

    private IQueryable<string> TeacherIds() =>
        from ur in _context.UserRoles
        join r in _context.Roles on ur.RoleId equals r.Id
        where r.Name == Roles.Teacher
        select ur.UserId;

    private async Task<ServiceResult<Course>> LoadCourseAsync(int courseId, ResourceViewer viewer, Func<CourseViewerRole, bool> allowed,
        bool allowArchived = false)
    {
        var course = await _context.Courses.FirstOrDefaultAsync(c => c.Id == courseId);
        return course == null
            ? ServiceResult<Course>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound)
            : await CourseChecks.CheckAsync(_context, course, viewer, allowed, allowArchived, course);
    }
}
