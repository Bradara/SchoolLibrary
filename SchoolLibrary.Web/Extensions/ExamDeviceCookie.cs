namespace SchoolLibrary.Extensions;

/// <summary>
/// The exam attempts started in this browser, kept in a cookie the page scripts cannot read. Students are not
/// signed in, so this is how an unfinished attempt is tied to the browser it was started in: entering the
/// same code, name and number elsewhere does not resume it (unless the teacher allows it).
/// </summary>
public static class ExamDeviceCookie
{
    public const string Name = "sl-exams";
    public const int MaxTokens = 20;
    private const char Separator = '.';

    public static IReadOnlyCollection<Guid> Read(HttpRequest request)
    {
        var value = request.Cookies[Name];
        if (string.IsNullOrEmpty(value))
        {
            return Array.Empty<Guid>();
        }

        return value.Split(Separator, StringSplitOptions.RemoveEmptyEntries)
            .Take(MaxTokens)
            .Select(part => Guid.TryParseExact(part, "N", out var token) ? token : Guid.Empty)
            .Where(token => token != Guid.Empty)
            .Distinct()
            .ToList();
    }

    /// <summary>Adds an attempt to the browser's list (the newest first, at most <see cref="MaxTokens"/>).</summary>
    public static void Remember(HttpContext context, Guid token)
    {
        var tokens = new[] { token }
            .Concat(Read(context.Request).Where(known => known != token))
            .Take(MaxTokens)
            .Select(t => t.ToString("N"));

        context.Response.Cookies.Append(Name, string.Join(Separator, tokens), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/", // cookie paths are case-sensitive, the site's addresses are not
            IsEssential = true, // needed to take the exam, not for tracking
            MaxAge = TimeSpan.FromDays(60)
        });
    }
}
