namespace SchoolLibrary.MdPreview;

/// <summary>The command line: <c>sl-md-preview [file.md] [--port N] [--site URL] [--no-browser] [--serve]</c>.</summary>
public sealed record PreviewOptions(string? File, int Port, Uri Site, bool OpenBrowser, bool Serve)
{
    public const int DefaultPort = 5190;
    public static readonly Uri DefaultSite = new("https://pmglibrary.duckdns.org/");

    public const string Usage = """
        Usage: sl-md-preview <file.md> [--port N] [--site URL] [--no-browser]
          Opens a live preview of a SchoolLibrary Markdown document in the browser.
          The preview server starts in the background and stops after 30 minutes without viewers.
          --port        local port (default 5190)
          --site        SchoolLibrary address for pictures uploaded to the site (default https://pmglibrary.duckdns.org)
          --no-browser  print the address instead of opening the browser
        """;

    /// <summary>Reads the arguments; returns null (with a reason) when they are not valid.</summary>
    public static PreviewOptions? Parse(IReadOnlyList<string> args, out string? error)
    {
        string? file = null;
        var port = DefaultPort;
        var site = DefaultSite;
        var openBrowser = true;
        var serve = false;
        error = null;

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--port":
                    if (i + 1 >= args.Count || !int.TryParse(args[++i], out port) || port is < 1024 or > 65535)
                    {
                        error = "--port needs a number between 1024 and 65535.";
                        return null;
                    }
                    break;
                case "--site":
                    if (i + 1 >= args.Count
                        || !Uri.TryCreate(args[++i].TrimEnd('/') + "/", UriKind.Absolute, out var parsed)
                        || parsed.Scheme is not ("http" or "https"))
                    {
                        error = "--site needs an http(s) address.";
                        return null;
                    }
                    site = parsed;
                    break;
                case "--no-browser":
                    openBrowser = false;
                    break;
                case "--serve":
                    serve = true;
                    break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal) || file != null)
                    {
                        error = $"Unknown argument: {args[i]}";
                        return null;
                    }
                    file = args[i];
                    break;
            }
        }

        if (!serve && file == null)
        {
            error = "No file given.";
            return null;
        }

        return new PreviewOptions(file, port, site, openBrowser, serve);
    }
}
