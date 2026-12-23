using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Quizzes;

public class PracticeService : IPracticeService
{
    /// <summary>How many archived runs of one quiz a student keeps; the oldest are removed.</summary>
    public const int MaxArchived = 20;

    /// <summary>The most questions in a run of only the hard ones.</summary>
    public const int MaxHardQuestions = 20;

    private const int MaxPageSize = 50;

    private readonly ApplicationDbContext _context;
    private readonly IQuizItemService _items;
    private readonly CodeGrader? _codeGrader;

    /// <param name="codeGrader">Runs the code answers; null when no sandbox server is configured.</param>
    public PracticeService(ApplicationDbContext context, IQuizItemService items, CodeGrader? codeGrader = null)
    {
        _context = context;
        _items = items;
        _codeGrader = codeGrader;
    }

    public async Task<ServiceResult<PracticeRun>> GetOrStartAsync(int quizId, string userId)
    {
        var quiz = await FindQuizAsync(quizId, userId);
        if (quiz == null)
        {
            return ServiceResult<PracticeRun>.Failure(ServiceError.NotFound, "Упражнението не е намерено.");
        }

        var current = await CurrentAsync(quizId, userId);

        // The teacher deleted every question of an unfinished run: nothing is left to solve in it
        if (current is { SubmittedOn: null, Questions.Count: 0 })
        {
            _context.PracticeSessions.Remove(current);
            await _context.SaveChangesAsync();
            current = null;
        }

        return ServiceResult<PracticeRun>.Success(await BuildAsync(current ?? await StartAsync(quiz, userId), quiz));
    }

    public async Task<ServiceResult<PracticeSaveState>> SaveAsync(int sessionId, string userId,
        IReadOnlyDictionary<int, SubmittedAnswer> answers, IReadOnlyDictionary<int, int>? wrongChecks = null)
    {
        var session = await FindOwnAsync(sessionId, userId);
        if (session == null)
        {
            return ServiceResult<PracticeSaveState>.Failure(ServiceError.NotFound, "Упражнението не е намерено.");
        }

        if (session.ArchivedOn != null)
        {
            return ServiceResult<PracticeSaveState>.Success(PracticeSaveState.Archived);
        }

        if (session.SubmittedOn != null)
        {
            return ServiceResult<PracticeSaveState>.Success(PracticeSaveState.Submitted);
        }

        KeepAnswers(session, answers, wrongChecks);
        await _context.SaveChangesAsync();
        return ServiceResult<PracticeSaveState>.Success(PracticeSaveState.Saved);
    }

    public async Task<ServiceResult<QuizResult>> SubmitAsync(int sessionId, string userId,
        IReadOnlyDictionary<int, SubmittedAnswer> answers, IReadOnlyDictionary<int, int>? wrongChecks = null)
    {
        var session = await FindOwnAsync(sessionId, userId);
        if (session == null)
        {
            return ServiceResult<QuizResult>.Failure(ServiceError.NotFound, "Упражнението не е намерено.");
        }

        if (session.SubmittedOn != null)
        {
            // A double click, or the same run open on two pages: the first submission counts
            return ServiceResult<QuizResult>.Success((await BuildAsync(session, session.Quiz)).Result!);
        }

        if (session.ArchivedOn != null)
        {
            return ServiceResult<QuizResult>.Failure(ServiceError.Conflict,
                "Това решаване е приключено, защото упражнението е започнато отначало.");
        }

        // Saved before grading, so nothing is lost if running the programs fails
        KeepAnswers(session, answers, wrongChecks);
        await _context.SaveChangesAsync();

        var questions = await LoadQuestionsAsync(session, session.Quiz);
        var given = ExamDraft.Parse(session.Answers);
        var checks = session.Questions.ToDictionary(q => q.QuestionId, q => q.WrongChecks);
        var code = await CodeAnswers.RunAsync(_codeGrader, questions, given, checks);
        if (_codeGrader != null && code.Values.Any(c => c.Results?.Status == CodeGradeStatus.NotChecked))
        {
            // Stored now, the program would stay at 0 points for good and look like a hard question
            return ServiceResult<QuizResult>.Failure(ServiceError.Conflict,
                "Сървърът за проверка на програми не е достъпен. Отговорите са запазени — опитайте да предадете отново след малко.");
        }

        var result = QuizGrading.Grade(session.Quiz, questions, given, code);
        var rows = session.Questions.ToDictionary(q => q.QuestionId);
        foreach (var graded in result.Questions)
        {
            var row = rows[graded.Question.Id];
            row.IsAnswered = !graded.Answer.IsEmpty;
            row.IsCorrect = graded.IsCorrect;
            row.AwardedPoints = graded.AwardedPoints;
            row.MaxPoints = QuizGrading.MaxPoints(graded.Question);
            row.CodeResults = graded.CodeResults?.ToJson();
        }

        session.Score = result.Score;
        session.MaxScore = result.MaxScore;
        session.SubmittedOn = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return ServiceResult<QuizResult>.Success(result);
    }

    public async Task<ServiceResult<PracticeRun>> RestartAsync(int quizId, string userId, PracticeKind kind = PracticeKind.Full)
    {
        var quiz = await FindQuizAsync(quizId, userId);
        if (quiz == null)
        {
            return ServiceResult<PracticeRun>.Failure(ServiceError.NotFound, "Упражнението не е намерено.");
        }

        if (kind == PracticeKind.HardOnly && (await HistoryAsync(quizId, userId)).Hard.Count == 0)
        {
            return ServiceResult<PracticeRun>.Failure(ServiceError.Conflict, "Няма трудни за вас въпроси в това упражнение.");
        }

        var current = await CurrentAsync(quizId, userId);
        if (current != null)
        {
            if (current.SubmittedOn == null && current.Answers == null)
            {
                _context.PracticeSessions.Remove(current);
            }
            else
            {
                current.ArchivedOn = DateTime.UtcNow;
            }

            // Saved before the new run is added: the database allows one current run at a time
            await _context.SaveChangesAsync();
            await TrimArchiveAsync(quizId, userId);
        }

        return ServiceResult<PracticeRun>.Success(await BuildAsync(await StartAsync(quiz, userId, kind), quiz));
    }

    public async Task<PagedResult<PracticeQuizItem>> GetOwnAsync(string userId, int page, int pageSize = 10)
    {
        // Submitted without an answer still counts as solved; opened and left does not
        var own = _context.PracticeSessions.AsNoTracking()
            .Where(s => s.UserId == userId && (s.SubmittedOn != null || s.Answers != null));
        var quizzes = own.GroupBy(s => s.QuizId).Select(g => new { QuizId = g.Key, Last = g.Max(s => s.UpdatedOn) });

        var totalCount = await quizzes.CountAsync();
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        page = Math.Clamp(page, 1, Math.Max((int)Math.Ceiling(totalCount / (double)pageSize), 1));
        var ids = await quizzes
            .OrderByDescending(q => q.Last)
            .ThenBy(q => q.QuizId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(q => q.QuizId)
            .ToListAsync();

        // Open again only while the viewer may still practise it (published, and its course lets them in)
        var practisable = await _context.Quizzes.PractisableBy(PracticeAccess.ForUser(userId))
            .Where(q => ids.Contains(q.Id))
            .Select(q => q.Id)
            .ToListAsync();

        var rows = await own
            .Where(s => ids.Contains(s.QuizId))
            .OrderByDescending(s => s.StartedOn)
            .ThenByDescending(s => s.Id)
            .Select(s => new
            {
                Session = s,
                s.Quiz.Title,
                IsOpen = practisable.Contains(s.QuizId),
                Questions = s.Questions.Count(q => q.Question.Type != QuestionType.Description),
                Answered = s.Questions.Count(q => q.IsAnswered)
            })
            .ToListAsync();

        var items = new List<PracticeQuizItem>();
        foreach (var id in ids)
        {
            var runs = rows.Where(r => r.Session.QuizId == id).ToList();
            var isOpen = runs[0].IsOpen;
            var hard = isOpen ? (await HistoryAsync(id, userId)).Hard.Count : 0;
            items.Add(new PracticeQuizItem(id, runs[0].Title, isOpen, hard, runs.Select(r => new PracticeRunItem(
                r.Session.Id, r.Session.Kind, r.Session.StartedOn, r.Session.UpdatedOn, r.Session.SubmittedOn, r.Session.ArchivedOn,
                // The rows say what is answered only once the run is graded
                r.Questions, r.Session.SubmittedOn != null ? r.Answered : ExamDraft.Parse(r.Session.Answers).Count,
                r.Session.Score, r.Session.MaxScore)).ToList()));
        }

        return new PagedResult<PracticeQuizItem>(items, totalCount, page, pageSize);
    }

    public async Task<IReadOnlyDictionary<int, PracticeProgress>> GetProgressAsync(string userId, IReadOnlyCollection<int> quizIds)
    {
        if (quizIds.Count == 0)
        {
            return new Dictionary<int, PracticeProgress>();
        }

        var ids = quizIds.Distinct().ToList();
        var runs = await _context.PracticeSessions.AsNoTracking()
            .Where(s => s.UserId == userId && ids.Contains(s.QuizId) && (s.SubmittedOn != null || s.Answers != null))
            .Select(s => new { s.QuizId, s.Kind, s.SubmittedOn, s.ArchivedOn, s.Answers, s.Score, s.MaxScore })
            .ToListAsync();

        var progress = new Dictionary<int, PracticeProgress>();
        foreach (var group in runs.GroupBy(r => r.QuizId))
        {
            // Results of a run of only the hard questions are not comparable with the whole quiz
            var full = group.Where(r => r.SubmittedOn != null && r.Kind == PracticeKind.Full)
                .OrderByDescending(r => r.SubmittedOn)
                .Select(r => QuizGradeScale.Percent(r.Score, r.MaxScore))
                .ToList();
            var inProgress = group.Any(r => r.ArchivedOn == null && r.SubmittedOn == null && ExamDraft.Parse(r.Answers).Count > 0);
            progress[group.Key] = new PracticeProgress(inProgress,
                full.Count == 0 ? null : full[0], full.Count == 0 ? null : full.Max(), group.Count(r => r.SubmittedOn != null));
        }

        return progress;
    }

    public async Task<ServiceResult<PracticeRun>> GetRunAsync(int sessionId, string userId)
    {
        var session = await FindOwnAsync(sessionId, userId);
        if (session == null)
        {
            return ServiceResult<PracticeRun>.Failure(ServiceError.NotFound, "Упражнението не е намерено.");
        }

        var run = await BuildAsync(session, session.Quiz);
        if (run.Result == null && run.ArchivedOn != null)
        {
            var code = run.Questions.Where(q => q.Type == QuestionType.Code).ToDictionary(q => q.Id,
                q => new CodeOutcome(run.Answers.GetValueOrDefault(q.Id)?.Text ?? string.Empty, 0, false, null));
            run = run with { Result = QuizGrading.Grade(session.Quiz, run.Questions, run.Answers, code) };
        }

        return ServiceResult<PracticeRun>.Success(run);
    }

    private Task<Quiz?> FindQuizAsync(int quizId, string userId)
        => _context.Quizzes.AsNoTracking()
            .PractisableBy(PracticeAccess.ForUser(userId))
            .FirstOrDefaultAsync(q => q.Id == quizId);

    private Task<PracticeSession?> CurrentAsync(int quizId, string userId)
        => _context.PracticeSessions
            .Include(s => s.Questions)
            .FirstOrDefaultAsync(s => s.QuizId == quizId && s.UserId == userId && s.ArchivedOn == null);

    // Only the student's own run, and only while the quiz can be practised
    private Task<PracticeSession?> FindOwnAsync(int sessionId, string userId)
        => _context.PracticeSessions
            .Include(s => s.Quiz)
            .Include(s => s.Questions)
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId
                && _context.Quizzes.PractisableBy(PracticeAccess.ForUser(userId)).Any(q => q.Id == s.QuizId));

    // A new run with the questions drawn now; a quiz without questions is not stored
    private async Task<PracticeSession> StartAsync(Quiz quiz, string userId, PracticeKind kind = PracticeKind.Full)
    {
        var seed = Random.Shared.Next();
        var now = DateTime.UtcNow;
        var session = new PracticeSession
        {
            UserId = userId, QuizId = quiz.Id, Kind = kind, Seed = seed, StartedOn = now, UpdatedOn = now
        };

        var rng = new Random(seed);
        var history = await HistoryAsync(quiz.Id, userId);
        var questionIds = kind == PracticeKind.HardOnly
            ? QuizShuffle.Shuffle(history.Hard.Order(), rng).Take(MaxHardQuestions)
            : (await _items.ResolveAsync(quiz.Id, rng, history)).Select(q => q.Id);
        foreach (var questionId in questionIds)
        {
            session.Questions.Add(new PracticeAnswer { QuestionId = questionId, Order = session.Questions.Count + 1 });
        }

        if (session.Questions.Count == 0)
        {
            return session;
        }

        _context.PracticeSessions.Add(session);
        try
        {
            await _context.SaveChangesAsync();
            return session;
        }
        catch (DbUpdateException)
        {
            // Two pages started the quiz at once and the unique index let one through: both go on with that run
            _context.ChangeTracker.Clear();
            var other = await CurrentAsync(quiz.Id, userId);
            if (other == null)
            {
                throw;
            }

            return other;
        }
    }

    // How the student did on the questions this quiz can serve now (its own, pinned, or in a section it draws
    // from), in any practice: a bank question solved in another quiz counts as well. Programs that could not be
    // checked say nothing about the student
    private async Task<QuestionHistory> HistoryAsync(int quizId, string userId)
    {
        var pinned = _context.QuizItems.Where(i => i.QuizId == quizId && i.QuestionId != null).Select(i => i.QuestionId);
        var sections = _context.QuizItems.Where(i => i.QuizId == quizId && i.SectionId != null).Select(i => i.SectionId);
        var answers = await _context.PracticeAnswers.AsNoTracking()
            .Where(a => a.Session.UserId == userId && a.Session.SubmittedOn != null && a.IsAnswered && a.MaxPoints > 0
                && (a.CodeResults == null || !a.CodeResults.Contains(NotCheckedMark))
                && (a.Question.QuizId == quizId || pinned.Contains(a.QuestionId) || sections.Contains(a.Question.SectionId)))
            .OrderBy(a => a.Session.SubmittedOn)
            .ThenBy(a => a.SessionId)
            .Select(a => new { a.QuestionId, a.IsCorrect })
            .ToListAsync();
        return QuestionHistory.From(answers.Select(a => (a.QuestionId, a.IsCorrect)));
    }

    // How StoredCodeResults writes the status of a program the server did not run
    private const string NotCheckedMark = "\"Status\":\"" + nameof(CodeGradeStatus.NotChecked) + "\"";

    // Puts the answers to the run's own questions on it. The wrong checks never go down, so a page opened
    // earlier cannot take them back
    private static void KeepAnswers(PracticeSession session, IReadOnlyDictionary<int, SubmittedAnswer> answers,
        IReadOnlyDictionary<int, int>? wrongChecks)
    {
        session.Answers = ExamDraft.Serialize(answers, session.Questions.Select(q => q.QuestionId).ToHashSet());
        session.UpdatedOn = DateTime.UtcNow;
        foreach (var question in session.Questions)
        {
            var wrong = Math.Clamp(wrongChecks?.GetValueOrDefault(question.QuestionId) ?? 0, 0, CodePenalty.MaxChecksPerQuestion);
            question.WrongChecks = Math.Max(question.WrongChecks, wrong);
        }
    }

    private async Task TrimArchiveAsync(int quizId, string userId)
    {
        var old = await _context.PracticeSessions
            .Where(s => s.QuizId == quizId && s.UserId == userId && s.ArchivedOn != null)
            .OrderByDescending(s => s.StartedOn)
            .ThenByDescending(s => s.Id)
            .Skip(MaxArchived)
            .ToListAsync();
        if (old.Count > 0)
        {
            _context.PracticeSessions.RemoveRange(old); // the database removes their questions
            await _context.SaveChangesAsync();
        }
    }

    // The run's questions in order, not tracked, with the options in the order the student first saw
    private async Task<IReadOnlyList<Question>> LoadQuestionsAsync(PracticeSession session, Quiz quiz)
    {
        var order = session.Questions.ToDictionary(q => q.QuestionId, q => q.Order);
        var ids = order.Keys.ToList();
        var questions = await _context.Questions.AsNoTracking()
            .Where(q => ids.Contains(q.Id))
            .Include(q => q.Options.OrderBy(o => o.Order).ThenBy(o => o.Id))
            .Include(q => q.TestCases.OrderBy(t => t.Order))
            .ToListAsync();

        if (quiz.ShuffleOptions)
        {
            questions.ForEach(q => QuizShuffle.ShuffleOptionsForRun(q, session.Seed));
        }

        return questions.OrderBy(q => order[q.Id]).ToList();
    }

    private async Task<PracticeRun> BuildAsync(PracticeSession session, Quiz quiz)
    {
        var questions = await LoadQuestionsAsync(session, quiz);
        var answers = ExamDraft.Parse(session.Answers);
        return new PracticeRun(session.Id, quiz, session.Kind, questions, answers,
            session.Questions.Where(q => q.WrongChecks > 0).ToDictionary(q => q.QuestionId, q => q.WrongChecks),
            session.StartedOn, session.UpdatedOn, session.SubmittedOn,
            session.SubmittedOn == null ? null : StoredResult(session, quiz, questions, answers),
            session.SubmittedOn == null ? 0 : (await HistoryAsync(quiz.Id, session.UserId)).Hard.Count,
            session.ArchivedOn);
    }

    // The result as it was graded: the stored points, also after the teacher edits a question (the right answers
    // shown are the current ones). Programs are not run again
    private static QuizResult StoredResult(PracticeSession session, Quiz quiz, IReadOnlyList<Question> questions,
        IReadOnlyDictionary<int, SubmittedAnswer> answers)
    {
        var rows = session.Questions.ToDictionary(q => q.QuestionId);
        foreach (var question in questions)
        {
            question.Points = (int)rows[question.Id].MaxPoints; // what it was worth then; not tracked
        }

        var code = questions.Where(q => q.Type == QuestionType.Code).ToDictionary(q => q.Id, q =>
            new CodeOutcome(answers.GetValueOrDefault(q.Id)?.Text ?? string.Empty, rows[q.Id].AwardedPoints, rows[q.Id].IsCorrect,
                StoredCodeResults.FromJson(rows[q.Id].CodeResults)));
        var graded = QuizGrading.Grade(quiz, questions, answers, code).Questions
            .Select(r => r with { AwardedPoints = rows[r.Question.Id].AwardedPoints, IsCorrect = rows[r.Question.Id].IsCorrect })
            .ToList();
        return new QuizResult(quiz, session.Score, session.MaxScore, graded);
    }
}
