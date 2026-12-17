using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Quizzes;

public class QuizCompositionService : IQuizCompositionService
{
    public const int MaxPageSize = 100;

    // Guards against an unexpected cycle in the parent links
    private const int MaxDepth = 100;

    private readonly ApplicationDbContext _context;
    private readonly ISectionService _sections;

    public QuizCompositionService(ApplicationDbContext context, ISectionService sections)
    {
        _context = context;
        _sections = sections;
    }

    public async Task<QuizComposition> GetCompositionAsync(int quizId)
    {
        var items = await _context.QuizItems.AsNoTracking()
            .Where(i => i.QuizId == quizId)
            .OrderBy(i => i.Order)
            .ThenBy(i => i.Id)
            .Include(i => i.Question)
            .ToListAsync();

        // Questions added straight to an older quiz, outside the bank
        var direct = await _context.Questions.AsNoTracking()
            .Where(q => q.QuizId == quizId && q.Type != QuestionType.Description)
            .Select(q => q.Points)
            .ToListAsync();

        // A question pinned twice is served once
        var pinned = items.Where(i => i.Question != null).Select(i => i.Question!).DistinctBy(q => q.Id).ToList();
        var pinnedIds = pinned.Select(q => q.Id).ToList();

        var drawnSections = items
            .Where(i => i.Kind == QuizItemKind.RandomFromSection && i.SectionId != null)
            .Select(i => i.SectionId!.Value)
            .Distinct()
            .ToList();
        var pools = (await _context.Questions.AsNoTracking()
                .Where(q => q.SectionId != null && drawnSections.Contains(q.SectionId.Value)
                    && q.Type != QuestionType.Description && !pinnedIds.Contains(q.Id))
                .Select(q => new { SectionId = q.SectionId!.Value, q.Points })
                .ToListAsync())
            .GroupBy(q => q.SectionId)
            .ToDictionary(g => g.Key, g => g.Select(q => q.Points).Order().ToList());

        var labels = await LabelsAsync(pinned.Where(q => q.SectionId != null).Select(q => q.SectionId!.Value).Concat(drawnSections));

        var rows = items
            .Select(i =>
            {
                var sectionId = i.Kind == QuizItemKind.RandomFromSection ? i.SectionId : i.Question?.SectionId;
                var pool = i.Kind == QuizItemKind.RandomFromSection && sectionId != null
                    ? pools.GetValueOrDefault(sectionId.Value)?.Count ?? 0
                    : 0;
                return new CompositionRow(i, sectionId == null ? null : labels.GetValueOrDefault(sectionId.Value), pool);
            })
            .ToList();

        var scored = pinned.Where(q => q.Type != QuestionType.Description).ToList();
        var min = direct.Sum() + scored.Sum(q => q.Points);
        var max = min;

        // Keyed by section id, 0 for questions outside the bank; in the order of first use
        var counts = new List<(int SectionId, int Count)>();
        if (direct.Count > 0)
        {
            counts.Add((0, direct.Count));
        }

        counts.AddRange(scored.GroupBy(q => q.SectionId ?? 0).Select(g => (g.Key, g.Count())));

        // Several draws from one section share its questions, so they are counted together
        foreach (var draw in items.Where(i => i.Kind == QuizItemKind.RandomFromSection && i.SectionId != null)
                     .GroupBy(i => i.SectionId!.Value))
        {
            var pool = pools.GetValueOrDefault(draw.Key) ?? [];
            var count = Math.Min(draw.Sum(i => i.PickCount ?? pool.Count), pool.Count);
            if (count == 0)
            {
                continue;
            }

            min += pool.Take(count).Sum();
            max += pool.TakeLast(count).Sum();
            counts.Add((draw.Key, count));
        }

        var topics = counts
            .GroupBy(c => c.SectionId)
            .Select(g => new CompositionTopic(labels.GetValueOrDefault(g.Key), g.Sum(c => c.Count)))
            .ToList();

        return new QuizComposition(rows, topics, topics.Sum(t => t.Count), min, max);
    }

    public async Task<BankOffer> GetOfferAsync(Quiz quiz, BankFilter filter, int page = 1, int pageSize = 20)
    {
        var pinned = (await _context.QuizItems.AsNoTracking()
                .Where(i => i.QuizId == quiz.Id && i.QuestionId != null)
                .Select(i => i.QuestionId!.Value)
                .ToListAsync())
            .ToHashSet();

        return await SearchAsync(quiz.OwnerId, pinned, filter, page, pageSize);
    }

    public Task<BankOffer> SearchBankAsync(string? ownerId, BankFilter filter, int page = 1, int pageSize = 20)
        => SearchAsync(ownerId, [], filter, page, pageSize);

    private async Task<BankOffer> SearchAsync(string? ownerId, HashSet<int> pinned, BankFilter filter, int page, int pageSize)
    {
        var sections = await _sections.GetAllForOwnerAsync(ownerId, filter.CategoryId, filter.GradeLevelId);
        var byId = sections.ToDictionary(s => s.Id);
        var tree = SectionPaths.Build(sections);
        var position = tree.Select((s, index) => (s.Id, index)).ToDictionary(s => s.Id, s => s.index);

        var sectionIds = byId.Keys.ToList();
        var bank = _context.Questions.AsNoTracking()
            .Where(q => q.SectionId != null && sectionIds.Contains(q.SectionId.Value));

        var drawable = (await bank
                .Where(q => q.Type != QuestionType.Description)
                .Select(q => new { q.Id, SectionId = q.SectionId!.Value })
                .ToListAsync())
            .ToLookup(q => q.SectionId, q => q.Id);
        var topics = tree
            .Select(s => new BankTopic(s.Id, byId[s.Id].Name, s.Path, Ancestors(byId[s.Id], byId).Count(),
                drawable[s.Id].Count(), drawable[s.Id].Count(id => !pinned.Contains(id))))
            .ToList();

        // A chosen topic that the subject or the grade leaves out is forgotten
        var chosen = filter.SectionId is { } wanted && byId.ContainsKey(wanted) ? filter.SectionId : null;
        if (chosen != null)
        {
            var subtree = sections
                .Where(s => s.Id == chosen || Ancestors(s, byId).Any(a => a.Id == chosen))
                .Select(s => s.Id)
                .ToList();
            bank = bank.Where(q => subtree.Contains(q.SectionId!.Value));
        }

        if (filter.Type is { } type)
        {
            bank = bank.Where(q => q.Type == type);
        }

        var term = SectionService.NormalizeSearch(filter.Search);
        if (term != null)
        {
            bank = bank.Where(q => q.Text.ToLower().Contains(term)
                || (q.Statement != null && q.Statement.ToLower().Contains(term)));
        }

        // The order of the topic tree is known only here, so the page is cut from the ids
        var ordered = (await bank.Select(q => new { q.Id, SectionId = q.SectionId!.Value, q.Order }).ToListAsync())
            .OrderBy(q => position[q.SectionId])
            .ThenBy(q => q.Order)
            .ThenBy(q => q.Id)
            .Select(q => q.Id)
            .ToList();

        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var totalPages = (int)Math.Ceiling(ordered.Count / (double)pageSize);
        page = Math.Clamp(page, 1, Math.Max(totalPages, 1));

        var ids = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var loaded = await _context.Questions.AsNoTracking()
            .Where(q => ids.Contains(q.Id))
            .Include(q => q.Options.OrderBy(o => o.Order))
            .ToDictionaryAsync(q => q.Id);

        var paths = tree.ToDictionary(s => s.Id, s => s.Path);
        var questions = ids
            .Where(loaded.ContainsKey)
            .Select(id => loaded[id])
            .Select(q => new BankQuestion(q, paths[q.SectionId!.Value], pinned.Contains(q.Id)))
            .ToList();

        return new BankOffer(topics, new PagedResult<BankQuestion>(questions, ordered.Count, page, pageSize), chosen);
    }

    /// <summary>The parents of a section, from the nearest one up, as far as they are loaded.</summary>
    private static IEnumerable<Section> Ancestors(Section section, IReadOnlyDictionary<int, Section> byId)
    {
        var current = section;
        for (var depth = 0; depth < MaxDepth && current.ParentId is { } parentId && byId.TryGetValue(parentId, out var parent); depth++)
        {
            yield return parent;
            current = parent;
        }
    }

    // Loads the sections with all their parents, one level of the tree at a time
    private async Task<Dictionary<int, SectionLabel>> LabelsAsync(IEnumerable<int> sectionIds)
    {
        var wanted = sectionIds.Distinct().ToList();
        var byId = new Dictionary<int, Section>();
        var missing = wanted;
        while (missing.Count > 0)
        {
            var batch = missing;
            var level = await _context.Sections.AsNoTracking()
                .Where(s => batch.Contains(s.Id))
                .Include(s => s.Categories)
                .Include(s => s.GradeLevels)
                .AsSplitQuery()
                .ToListAsync();
            level.ForEach(s => byId[s.Id] = s);
            missing = level
                .Where(s => s.ParentId != null && !byId.ContainsKey(s.ParentId.Value))
                .Select(s => s.ParentId!.Value)
                .Distinct()
                .ToList();
        }

        var bulgarian = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);
        return wanted.Where(byId.ContainsKey).ToDictionary(id => id, id =>
        {
            var chain = Ancestors(byId[id], byId).Prepend(byId[id]).Reverse().ToList();
            var root = chain[0];
            return new SectionLabel(id, string.Join(SectionPaths.Separator, chain.Select(s => s.Name)),
                root.Categories.OrderBy(c => c.Name, bulgarian).ToList(),
                root.GradeLevels.OrderBy(g => g.Number).ToList());
        });
    }
}
