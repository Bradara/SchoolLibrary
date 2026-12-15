using System.Globalization;

namespace SchoolLibrary.Extensions;

/// <summary>
/// Which draw of each practice quiz this browser is solving (quiz id and seed), so leaving a practice, for
/// example for another stop of the lesson, and coming back shows the same questions in the same order.
/// It holds no answers and nothing about the student.
/// </summary>
public static class PracticeSeedCookie
{
    public const string Name = "sl-practice";
    public const int MaxQuizzes = 30;
    private const char Separator = '.';
    private const char SeedSeparator = '-';

    /// <summary>The seed of the quiz's current draw; null when the browser has none.</summary>
    public static int? Read(HttpRequest request, int quizId)
    {
        foreach (var (id, seed) in ReadAll(request))
        {
            if (id == quizId)
            {
                return seed;
            }
        }

        return null;
    }

    /// <summary>Sets the quiz's draw (the newest first, at most <see cref="MaxQuizzes"/>).</summary>
    public static void Remember(HttpContext context, int quizId, int seed)
    {
        var entries = new[] { (QuizId: quizId, Seed: seed) }
            .Concat(ReadAll(context.Request).Where(known => known.QuizId != quizId))
            .Take(MaxQuizzes)
            .Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.QuizId}{SeedSeparator}{e.Seed}"));

        context.Response.Cookies.Append(Name, string.Join(Separator, entries), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/", // cookie paths are case-sensitive, the site's addresses are not
            IsEssential = true, // needed to go on with a practice, not for tracking
            MaxAge = TimeSpan.FromDays(7)
        });
    }

    // Anything that is not "quiz-seed" with two non-negative numbers is skipped
    private static List<(int QuizId, int Seed)> ReadAll(HttpRequest request)
    {
        var entries = new List<(int, int)>();
        foreach (var part in (request.Cookies[Name] ?? string.Empty)
            .Split(Separator, StringSplitOptions.RemoveEmptyEntries)
            .Take(MaxQuizzes))
        {
            var numbers = part.Split(SeedSeparator);
            if (numbers.Length == 2
                && int.TryParse(numbers[0], NumberStyles.None, CultureInfo.InvariantCulture, out var quizId)
                && int.TryParse(numbers[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
            {
                entries.Add((quizId, seed));
            }
        }

        return entries;
    }
}
