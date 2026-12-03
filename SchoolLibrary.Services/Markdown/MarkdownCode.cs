using System.Net;
using System.Text.RegularExpressions;
using ColorCode;

namespace SchoolLibrary.Services.Markdown;

/// <summary>
/// Colors the code blocks of sanitized Markdown HTML whose language is known (```csharp, ```python, …).
/// It runs after the sanitizer, like the graphs: the block's text is decoded, colored by ColorCode on
/// the server (no script in the browser) and put back as encoded text in spans whose classes are
/// renamed to "tok-…", so they never meet the site's own classes. The result is checked to hold no
/// other markup; if it does, the block stays plain text.
/// </summary>
public static partial class MarkdownCode
{
    /// <summary>Longer blocks are left plain, so a huge paste cannot slow the page down.</summary>
    public const int MaxHighlightedLength = 20_000;

    public const int MaxHighlightedBlocks = 100;

    /// <summary>The names written after ``` and the language each one means, with the name shown on the block.</summary>
    private static readonly Dictionary<string, (string Id, string Label)> Names = new(StringComparer.Ordinal)
    {
        ["csharp"] = ("c#", "C#"),
        ["cs"] = ("c#", "C#"),
        ["c#"] = ("c#", "C#"),
        ["python"] = ("python", "Python"),
        ["py"] = ("python", "Python"),
        ["python3"] = ("python", "Python"),
        ["java"] = ("java", "Java"),
        ["javascript"] = ("javascript", "JavaScript"),
        ["js"] = ("javascript", "JavaScript"),
        ["typescript"] = ("typescript", "TypeScript"),
        ["ts"] = ("typescript", "TypeScript"),
        ["cpp"] = ("cpp", "C++"),
        ["c++"] = ("cpp", "C++"),
        ["c"] = ("cpp", "C"),
        ["sql"] = ("sql", "SQL"),
        ["html"] = ("html", "HTML"),
        ["xml"] = ("xml", "XML"),
        ["css"] = ("css", "CSS"),
        ["json"] = ("json", "JSON"),
        ["php"] = ("php", "PHP"),
        ["powershell"] = ("powershell", "PowerShell"),
        ["ps1"] = ("powershell", "PowerShell"),
    };

    /// <summary>The classes Markdig gives these blocks; the sanitizer keeps only them.</summary>
    public static IEnumerable<string> BlockClasses => Names.Keys.Select(name => "language-" + name);

    [GeneratedRegex("<pre><code class=\"language-(?<name>[^\"]+)\">(?<source>.*?)</code></pre>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Block();

    [GeneratedRegex("^<div class=\"[^\"]*\"><pre>\\r?\\n?(?<body>.*?)\\r?\\n?</pre></div>\\s*$",
        RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Wrapper();

    // The only markup allowed in the colored text: spans with a plain class name, or without one
    [GeneratedRegex("<(?!span class=\"[A-Za-z]+\">|span>|/span>)",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OtherMarkup();

    [GeneratedRegex("<span class=\"(?<name>[A-Za-z]+)\">",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SpanClass();

    private static readonly HtmlClassFormatter Formatter = new();

    public static string Highlight(string html)
    {
        if (!html.Contains("<pre><code class=\"language-", StringComparison.Ordinal))
        {
            return html;
        }

        var count = 0;
        return Block().Replace(html, match =>
        {
            if (!Names.TryGetValue(match.Groups["name"].Value, out var language)
                || ++count > MaxHighlightedBlocks)
            {
                return match.Value;
            }

            var encoded = match.Groups["source"].Value;
            var colored = encoded.Length <= MaxHighlightedLength ? Color(encoded, language.Id) : null;

            return $"<pre class=\"sl-code\" data-lang=\"{language.Label}\"><code>{colored ?? encoded}</code></pre>";
        });
    }

    /// <summary>The colored text of a block, or null to keep it plain.</summary>
    private static string? Color(string encoded, string languageId)
    {
        var language = Languages.FindById(languageId);
        if (language == null)
        {
            return null;
        }

        try
        {
            var source = WebUtility.HtmlDecode(encoded).TrimEnd('\n');
            var wrapper = Wrapper().Match(Formatter.GetHtmlString(source, language));
            if (!wrapper.Success)
            {
                return null;
            }

            var body = wrapper.Groups["body"].Value.Replace("\r\n", "\n").TrimEnd('\n');
            if (OtherMarkup().IsMatch(body))
            {
                return null;
            }

            return SpanClass().Replace(body, span => $"<span class=\"tok-{span.Groups["name"].Value}\">") + "\n";
        }
        catch (Exception e) when (e is RegexMatchTimeoutException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
