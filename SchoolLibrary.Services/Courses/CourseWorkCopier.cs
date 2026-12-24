using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// Copies what the students work on in a course: the practices with their questions, the exams and the assignments.
/// Everything becomes the new course's own and belongs to the one who copies; nothing points to the question bank or
/// the grade scales of another teacher. The rows are saved by the caller.
/// </summary>
internal sealed class CourseWorkCopier
{
    private readonly ApplicationDbContext _context;
    private readonly CopiedFiles _files;
    private readonly Course _source;
    private readonly Course _course;
    private readonly DateTime _now;
    private readonly bool _onlyPublic;

    private readonly Dictionary<int, Question> _bankQuestions = new();
    private readonly Dictionary<int, GradeScale> _scales = new();
    private readonly HashSet<string> _codes = new();
    private Section? _section;

    public CourseWorkCopier(
        ApplicationDbContext context, CopiedFiles files, Course source, Course course, DateTime now, bool onlyPublic)
    {
        _context = context;
        _files = files;
        _source = source;
        _course = course;
        _now = now;
        _onlyPublic = onlyPublic;
    }

    /// <summary>The copies by the id of the original.</summary>
    public Dictionary<int, Quiz> Quizzes { get; } = new();
    public Dictionary<int, ExamAssignment> Exams { get; } = new();
    public Dictionary<int, Assignment> Assignments { get; } = new();

    /// <summary>The quizzes that lost a random draw, because it was from another teacher's bank.</summary>
    public List<string> SkippedDraws { get; } = new();

    /// <summary>The new section with copies of another teacher's questions, or null when none were needed.</summary>
    public string? SectionName => _section?.Name;

    /// <summary>
    /// Everything of the course, or only the practices a guest can open now: the exams and the assignments are for the
    /// course's own students.
    /// </summary>
    public async Task CopyAsync(CancellationToken cancellationToken)
    {
        if (_onlyPublic)
        {
            await CopyQuizzesAsync(
                _context.Quizzes.PractisableBy(ResourceViewer.Anonymous).Where(q => q.CourseId == _source.Id), cancellationToken);
            return;
        }

        var exams = await _context.ExamAssignments
            .Where(e => e.CourseId == _source.Id)
            .OrderBy(e => e.Id)
            .ToListAsync(cancellationToken);

        // The course's own practices, and those of other teachers given as its exams: with a link, their owner could
        // delete the new exam together with the quiz
        var examQuizIds = exams.Select(e => e.QuizId).ToList();
        await CopyQuizzesAsync(_context.Quizzes.Where(q => q.CourseId == _source.Id
            || (examQuizIds.Contains(q.Id) && q.OwnerId != _course.OwnerId)), cancellationToken);

        foreach (var exam in exams)
        {
            Exams.Add(exam.Id, await CopyExamAsync(exam, cancellationToken));
        }

        var assignments = await _context.Assignments
            .Where(a => a.CourseId == _source.Id)
            .Include(a => a.Files)
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        foreach (var assignment in assignments)
        {
            Assignments.Add(assignment.Id, await CopyAssignmentAsync(assignment, cancellationToken));
        }
    }

    // ---------- Practices ----------

    private async Task CopyQuizzesAsync(IQueryable<Quiz> query, CancellationToken cancellationToken)
    {
        var quizzes = await query
            .Include(q => q.Questions).ThenInclude(q => q.Options)
            .Include(q => q.Questions).ThenInclude(q => q.TestCases)
            .Include(q => q.Items).ThenInclude(i => i.Section)
            .Include(q => q.Items).ThenInclude(i => i.Question).ThenInclude(q => q!.Section)
            .Include(q => q.Items).ThenInclude(i => i.Question).ThenInclude(q => q!.Options)
            .Include(q => q.Items).ThenInclude(i => i.Question).ThenInclude(q => q!.TestCases)
            .OrderBy(q => q.Id)
            .ToListAsync(cancellationToken);
        foreach (var quiz in quizzes)
        {
            Quizzes.Add(quiz.Id, await CopyQuizAsync(quiz, cancellationToken));
        }
    }

    private async Task<Quiz> CopyQuizAsync(Quiz original, CancellationToken cancellationToken)
    {
        var copy = new Quiz
        {
            Title = original.Title,
            Description = original.Description,
            Mode = original.Mode,
            TimeLimitMinutes = original.TimeLimitMinutes,
            MaxLeaves = original.MaxLeaves,
            ShuffleQuestions = original.ShuffleQuestions,
            ShuffleOptions = original.ShuffleOptions,
            OneQuestionPerPage = original.OneQuestionPerPage,
            CreatedOn = _now,
            OwnerId = _course.OwnerId,
            Course = _course
        };

        foreach (var question in original.Questions.OrderBy(q => q.Order).ThenBy(q => q.Id))
        {
            copy.Questions.Add(await CopyQuestionAsync(question, original.Title, cancellationToken));
        }

        foreach (var item in original.Items.OrderBy(i => i.Order).ThenBy(i => i.Id))
        {
            var question = item.Question;
            var section = item.Section;
            if (question != null && question.Section?.OwnerId != _course.OwnerId)
            {
                question = await CopyBankQuestionAsync(question, original.Title, cancellationToken);
            }
            else if (section != null && section.OwnerId != _course.OwnerId)
            {
                // The draw would open the whole section, with its answers, to the new owner of the quiz
                if (!SkippedDraws.Contains(original.Title))
                {
                    SkippedDraws.Add(original.Title);
                }

                continue;
            }

            copy.Items.Add(new QuizItem
            {
                Order = item.Order,
                Kind = item.Kind,
                Question = question,
                Section = section,
                PickCount = item.PickCount
            });
        }

        // A practice left without questions is not shown to the students
        copy.IsPublished = original.IsPublished && (copy.Questions.Count > 0 || copy.Items.Count > 0);
        return copy;
    }

    // Another teacher's question goes to a new section of the new owner's bank, once even when several quizzes have it
    private async Task<Question> CopyBankQuestionAsync(Question original, string quizTitle, CancellationToken cancellationToken)
    {
        if (_bankQuestions.TryGetValue(original.Id, out var known))
        {
            return known;
        }

        _section ??= new Section
        {
            Name = ReaderText.OneLine($"Въпроси от „{_source.Title}“", 100),
            OwnerId = _course.OwnerId,
            CreatedOn = _now,
            Categories = _source.Categories.ToList(),
            GradeLevels = _source.GradeLevels.ToList()
        };

        var copy = await CopyQuestionAsync(original, quizTitle, cancellationToken);
        copy.Order = _section.Questions.Count + 1;
        // Set from the question's side too: the section is saved only as part of the question that points to it
        copy.Section = _section;
        _section.Questions.Add(copy);
        _bankQuestions.Add(original.Id, copy);
        return copy;
    }

    private async Task<Question> CopyQuestionAsync(Question original, string quizTitle, CancellationToken cancellationToken)
    {
        var copy = new Question
        {
            Text = original.Text,
            TextFormat = original.TextFormat,
            Type = original.Type,
            Points = original.Points,
            CaseSensitive = original.CaseSensitive,
            Statement = original.Statement,
            CodeLanguage = original.CodeLanguage,
            AllOrNothing = original.AllOrNothing,
            CheckPenaltyPercent = original.CheckPenaltyPercent,
            AnswerPreload = original.AnswerPreload,
            Order = original.Order,
            Options = original.Options.Select(o => new AnswerOption
            {
                Text = o.Text,
                Fraction = o.Fraction,
                MatchText = o.MatchText,
                Tolerance = o.Tolerance,
                Order = o.Order
            }).ToList(),
            TestCases = original.TestCases.Select(t => new CodeTestCase
            {
                Stdin = t.Stdin,
                Expected = t.Expected,
                IsExample = t.IsExample,
                IsHidden = t.IsHidden,
                Weight = t.Weight,
                Order = t.Order
            }).ToList()
        };

        foreach (var image in original.Images.OrderBy(i => i.Number))
        {
            var key = await _files.CopyAsync(image.StorageKey, cancellationToken);
            if (key == null)
            {
                _files.Missing.Add($"Изображение във въпрос от „{quizTitle}“");
                copy.Text = QuestionImageMarkers.Remove(copy.Text, image.Number) ?? string.Empty;
                copy.Statement = QuestionImageMarkers.Remove(copy.Statement, image.Number);
                continue;
            }

            copy.Images.Add(new QuestionImage
            {
                Number = image.Number,
                StorageKey = key,
                FileName = image.FileName,
                ContentType = image.ContentType,
                SizeBytes = image.SizeBytes,
                AltText = image.AltText
            });
        }

        return copy;
    }

    // ---------- Exams and assignments ----------

    // Closed, so nobody takes it before the teacher opens it for the new class, and with a code of its own
    private async Task<ExamAssignment> CopyExamAsync(ExamAssignment original, CancellationToken cancellationToken)
    {
        string code;
        do
        {
            // The database does not know the codes of this copy yet
            code = await QuizCode.GenerateUniqueAsync(_context, QuizService.CodeLength);
        }
        while (!_codes.Add(code));

        var copy = new ExamAssignment
        {
            Course = _course,
            Code = code,
            TimeLimitMinutes = original.TimeLimitMinutes,
            MaxLeaves = original.MaxLeaves,
            CodeHints = original.CodeHints,
            OneQuestionPerPage = original.OneQuestionPerPage,
            IsOpen = false,
            ResultsReleased = false,
            GradingMethod = original.GradingMethod,
            GradeScale = await ScaleAsync(original.GradeScale, cancellationToken),
            CreatedOn = _now
        };

        // The copier's own quiz of the catalog stays the same quiz
        if (Quizzes.TryGetValue(original.QuizId, out var quiz))
        {
            copy.Quiz = quiz;
        }
        else
        {
            copy.QuizId = original.QuizId;
        }

        return copy;
    }

    // Open and without a deadline: last year's date would refuse every student
    private async Task<Assignment> CopyAssignmentAsync(Assignment original, CancellationToken cancellationToken)
    {
        var copy = new Assignment
        {
            Course = _course,
            Title = original.Title,
            Instructions = original.Instructions,
            AllowLate = original.AllowLate,
            AcceptsText = original.AcceptsText,
            AcceptsFiles = original.AcceptsFiles,
            MaxPoints = original.MaxPoints,
            HasGrade = original.HasGrade,
            GradingMethod = original.GradingMethod,
            GradeScale = await ScaleAsync(original.GradeScale, cancellationToken),
            IsOpen = true,
            CreatedOn = _now
        };

        foreach (var file in original.Files.OrderBy(f => f.Id))
        {
            var key = await _files.CopyAsync(file.StorageKey, cancellationToken);
            if (key == null)
            {
                _files.Missing.Add($"„{file.FileName}“ към заданието „{original.Title}“");
                continue;
            }

            copy.Files.Add(new AssignmentFile
            {
                StorageKey = key,
                FileName = file.FileName,
                SizeBytes = file.SizeBytes,
                UploadedOn = _now
            });
        }

        return copy;
    }

    // Grades follow the scales of the course's owner: their own scale, one of theirs with the same thresholds, or a
    // new one like the original
    private async Task<GradeScale?> ScaleAsync(GradeScale? original, CancellationToken cancellationToken)
    {
        if (original == null || original.OwnerId == _course.OwnerId)
        {
            return original;
        }

        if (_scales.TryGetValue(original.Id, out var known))
        {
            return known;
        }

        var own = await _context.GradeScales
            .Where(s => s.OwnerId == _course.OwnerId)
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken);
        own.AddRange(_scales.Values);

        var scale = own.FirstOrDefault(s => s.Three == original.Three && s.Four == original.Four
            && s.Five == original.Five && s.Six == original.Six);
        if (scale == null)
        {
            // The name is unique for the teacher
            var name = original.Name;
            for (var number = 2; own.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)); number++)
            {
                var ending = $" ({number})";
                name = original.Name[..Math.Min(original.Name.Length, GradeScale.NameMaxLength - ending.Length)] + ending;
            }

            scale = new GradeScale
            {
                Name = name,
                Three = original.Three,
                Four = original.Four,
                Five = original.Five,
                Six = original.Six,
                OwnerId = _course.OwnerId,
                CreatedOn = _now
            };
        }

        _scales.Add(original.Id, scale);
        return scale;
    }
}
