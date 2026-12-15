using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Exams;

public class ExamAnalysisService : IExamAnalysisService
{
    /// <summary>How many of the most frequent wrong answers are listed for a question.</summary>
    public const int MaxMistakes = 3;

    private const int MaxMistakeLength = 150;
    private const int NoTopic = 0;

    private readonly ApplicationDbContext _context;

    public ExamAnalysisService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ServiceResult<ExamAnalysis>> GetAsync(int examId, string userId, bool isAdministrator)
    {
        var exam = await _context.ExamAssignments.AsNoTracking()
            .Include(e => e.SchoolClass)
            .Include(e => e.Quiz)
            .FirstOrDefaultAsync(e => e.Id == examId);
        if (exam == null)
        {
            return ServiceResult<ExamAnalysis>.Failure(ServiceError.NotFound, "Изпитът не е намерен.");
        }

        if (!ExamPermissions.CanManage(exam.SchoolClass, userId, isAdministrator))
        {
            return ServiceResult<ExamAnalysis>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        var unfinished = await _context.QuizAttempts.CountAsync(a => a.ExamAssignmentId == examId && a.SubmittedOn == null);
        var attempts = await _context.QuizAttempts.AsNoTracking()
            .Where(a => a.ExamAssignmentId == examId && a.SubmittedOn != null)
            .OrderBy(a => a.StudentNumber!.Length)
            .ThenBy(a => a.StudentNumber)
            .ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.StudentName, a.StudentNumber })
            .ToListAsync();

        // The queries below stick to these attempts, so one handed in meanwhile does not come in halfway.
        // Each question is read once, not once per student
        var attemptIds = attempts.Select(a => a.Id).ToList();
        var served = await _context.AttemptQuestions.AsNoTracking()
            .Where(q => attemptIds.Contains(q.AttemptId) && q.Question.Type != QuestionType.Description)
            .Select(q => new { q.AttemptId, q.QuestionId })
            .ToListAsync();
        var answers = (await AnswersAsync(attemptIds)).ToDictionary(a => (a.AttemptId, a.QuestionId));
        var ids = served.Select(s => s.QuestionId).Distinct().ToList();
        var questions = await _context.Questions.AsNoTracking().IgnoreAutoIncludes()
            .Where(q => ids.Contains(q.Id))
            .Include(q => q.Options)
            .ToDictionaryAsync(q => q.Id);
        var topics = await TopicsAsync(questions.Values);

        var rows = served.Select(s =>
        {
            var question = questions[s.QuestionId];
            var answer = answers.GetValueOrDefault((s.AttemptId, s.QuestionId));
            var max = (decimal)QuizGrading.MaxPoints(question);
            return new Row(s.AttemptId, question, question.SectionId ?? NoTopic, answer,
                new PointShare(Math.Min(answer?.Points ?? 0, max), max));
        }).ToList();
        var pending = rows.RemoveAll(r => r.Answer?.Pending == true);

        var byAttempt = rows.ToLookup(r => r.AttemptId);
        var students = attempts.Select(a => new StudentAnalysis(a.Id, a.StudentName, a.StudentNumber, Sum(byAttempt[a.Id]),
            byAttempt[a.Id].GroupBy(r => r.TopicId).ToDictionary(g => g.Key, Sum))).ToList();

        var topicResults = rows.GroupBy(r => r.TopicId)
            .Select(g =>
            {
                var results = students.Where(s => s.Topics.ContainsKey(g.Key)).Select(s => s.Topics[g.Key]).ToList();
                var (name, path) = topics[g.Key];
                return new TopicAnalysis(g.Key == NoTopic ? null : g.Key, name, path, Sum(g),
                    g.Select(r => r.Question.Id).Distinct().Count(), results.Count, results.Count(r => r.IsWeak));
            })
            .OrderBy(t => t.Result.Percent)
            .ThenBy(t => t.Path, StringComparer.CurrentCulture)
            .ToList();

        var questionResults = rows.GroupBy(r => r.Question.Id)
            .Select(g => Analyse(g.ToList(), topics[g.First().TopicId].Path))
            .OrderBy(q => q.Result.Percent)
            .ThenByDescending(q => q.Answers)
            .ThenBy(q => q.Question.Id)
            .ToList();

        return ServiceResult<ExamAnalysis>.Success(
            new ExamAnalysis(exam, topicResults, questionResults, students, unfinished, pending));
    }

    // The stored answers. A program itself is not read: it is long and nothing here shows it
    private async Task<List<Answer>> AnswersAsync(List<int> attemptIds)
        => await _context.AttemptAnswers.AsNoTracking()
            .Where(a => attemptIds.Contains(a.AttemptId))
            .Select(a => new Answer(a.AttemptId, a.QuestionId, a.ManualPoints ?? a.AwardedPoints, a.CodeCheckPending, a.SelectedOptionId,
                a.ResponseText != null && a.ResponseText != "",
                a.Question.Type == QuestionType.Code ? null : a.ResponseText,
                a.Choices.Select(c => new Choice(c.OptionId, c.MatchedOptionId)).ToList()))
            .ToListAsync();

    // The name and the full path of every section the questions are in
    private async Task<Dictionary<int, (string Name, string Path)>> TopicsAsync(IEnumerable<Question> questions)
    {
        var sections = new Dictionary<int, Section>();
        var wanted = questions.Where(q => q.SectionId != null).Select(q => q.SectionId!.Value).ToHashSet();
        var leaves = wanted.ToList();
        while (wanted.Count > 0)
        {
            var found = await _context.Sections.AsNoTracking().Where(s => wanted.Contains(s.Id)).ToListAsync();
            found.ForEach(s => sections[s.Id] = s);
            wanted = found
                .Where(s => s.ParentId != null && !sections.ContainsKey(s.ParentId.Value))
                .Select(s => s.ParentId!.Value)
                .ToHashSet();
        }

        var paths = SectionPaths.Build(sections.Values).ToDictionary(p => p.Id, p => p.Path);
        var topics = leaves.ToDictionary(id => id, id => (sections[id].Name, paths[id]));
        topics[NoTopic] = ("Без тема", "Без тема");
        return topics;
    }

    private static QuestionAnalysis Analyse(IReadOnlyList<Row> rows, string topic)
    {
        int correct = 0, partial = 0, wrong = 0, skipped = 0;
        var mistakes = new List<string>();
        foreach (var row in rows)
        {
            if (row.Result.MaxPoints > 0 && row.Result.Points >= row.Result.MaxPoints)
            {
                correct++;
                continue;
            }

            if (row.Result.Points > 0)
            {
                partial++;
            }
            else if (row.Answer is not { IsEmpty: false })
            {
                skipped++;
                continue;
            }
            else
            {
                wrong++;
            }

            mistakes.AddRange(Mistakes(row.Question, row.Answer!).Distinct(StringComparer.OrdinalIgnoreCase));
        }

        var common = mistakes
            .GroupBy(m => m, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CommonMistake(g.Key, g.Count()))
            .OrderByDescending(m => m.Count)
            .ThenBy(m => m.Text, StringComparer.CurrentCulture)
            .Take(MaxMistakes)
            .ToList();
        return new QuestionAnalysis(rows[0].Question, topic, Sum(rows), correct, partial, wrong, skipped, common);
    }

    // What was wrong in an answer that did not earn full credit, in words the teacher can read
    private static IEnumerable<string> Mistakes(Question question, Answer answer)
    {
        var options = question.Options.ToDictionary(o => o.Id);
        switch (question.Type)
        {
            case QuestionType.SingleChoice:
            case QuestionType.TrueFalse:
                return answer.SelectedOptionId is int id && options.TryGetValue(id, out var picked) && !picked.IsCorrect
                    ? new[] { Shorten(picked.Text) }
                    : Array.Empty<string>();

            case QuestionType.MultipleChoice:
                var ticked = answer.Choices.Select(c => c.OptionId).ToHashSet();
                return question.Options.OrderBy(o => o.Order)
                    .Where(o => ticked.Contains(o.Id) != QuestionResult.Credits(o))
                    .Select(o => (ticked.Contains(o.Id) ? "отметнат: " : "пропуснат: ") + Shorten(o.Text));

            case QuestionType.Matching:
                return answer.Choices
                    .Where(c => options.ContainsKey(c.OptionId) && c.MatchedOptionId is int matched && options.ContainsKey(matched))
                    .Select(c => (Item: options[c.OptionId], Picked: options[c.MatchedOptionId!.Value].MatchText))
                    .Where(p => p.Picked != p.Item.MatchText)
                    .Select(p => $"{Shorten(p.Item.Text)} → {Shorten(p.Picked)}");

            case QuestionType.ShortAnswer:
            case QuestionType.Numerical:
                return new[] { Shorten(answer.Text) }.Where(t => t.Length > 0);

            default: // every program is different
                return Array.Empty<string>();
        }
    }

    private static string Shorten(string? text)
    {
        var line = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxMistakeLength ? line : line[..MaxMistakeLength] + "…";
    }

    private static PointShare Sum(IEnumerable<Row> rows)
        => rows.Aggregate(new PointShare(), (sum, r) => new PointShare(sum.Points + r.Result.Points, sum.MaxPoints + r.Result.MaxPoints));

    private sealed record Row(int AttemptId, Question Question, int TopicId, Answer? Answer, PointShare Result);

    private sealed record Choice(int OptionId, int? MatchedOptionId);

    private sealed record Answer(int AttemptId, int QuestionId, decimal Points, bool Pending, int? SelectedOptionId, bool HasText,
        string? Text, List<Choice> Choices)
    {
        public bool IsEmpty => SelectedOptionId == null && !HasText && Choices.Count == 0;
    }
}
