using System.Diagnostics;
using System.Text;

namespace SchoolLibrary.MdPreview;

// sl-md-preview <file.md>: makes sure the preview server runs (it starts in the background and outlives this
// process, so an editor that runs the command is not blocked), opens the file in it and the browser on it.
public static class PreviewProgram
{
    public static async Task<int> Main(string[] args)
    {
        var options = PreviewOptions.Parse(args, out var error);
        if (options == null)
        {
            Console.Error.WriteLine(error);
            Console.Error.WriteLine(PreviewOptions.Usage);
            return 2;
        }

        if (options.Serve)
        {
            await PreviewServer.RunAsync(options);
            return 0;
        }

        var baseUri = new Uri($"http://127.0.0.1:{options.Port}/");
        using var http = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(5) };

        if (!await IsRunningAsync(http))
        {
            StartServer(options);
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!await IsRunningAsync(http))
            {
                if (DateTime.UtcNow > deadline)
                {
                    Console.Error.WriteLine($"The preview server did not start on port {options.Port}. See {LogPath()}.");
                    return 1;
                }

                await Task.Delay(200);
            }
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/open")
        {
            Content = new StringContent(Path.GetFullPath(options.File!), Encoding.UTF8, "text/plain"),
        };
        request.Headers.Add(PreviewServer.OpenHeader, "1");
        using var response = await http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            Console.Error.WriteLine(body.Trim('"'));
            return 1;
        }

        var url = $"http://localhost:{options.Port}{body}";
        Console.WriteLine(url);
        if (options.OpenBrowser)
        {
            // In its own session and without the editor's output pipes: a browser started here would otherwise keep them
            var open = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            open.ArgumentList.Add("-c");
            open.ArgumentList.Add("exec setsid -f xdg-open \"$0\" >/dev/null 2>&1 </dev/null");
            open.ArgumentList.Add(url);
            Process.Start(open)?.WaitForExit();
        }

        return 0;
    }

    private static async Task<bool> IsRunningAsync(HttpClient http)
    {
        try
        {
            return await http.GetStringAsync("api/ping") == PreviewServer.Signature;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    // The server runs in its own session (setsid), with its output in a log file, so closing the editor or
    // the terminal does not stop it
    private static void StartServer(PreviewOptions options)
    {
        var program = Environment.ProcessPath!;
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("exec setsid -f \"$@\" >>\"$SL_PREVIEW_LOG\" 2>&1 </dev/null");
        start.ArgumentList.Add("sh");
        start.ArgumentList.Add(program);
        if (Path.GetFileNameWithoutExtension(program) == "dotnet")
        {
            start.ArgumentList.Add(typeof(PreviewServer).Assembly.Location);
        }

        start.ArgumentList.Add("--serve");
        start.ArgumentList.Add("--port");
        start.ArgumentList.Add(options.Port.ToString());
        start.ArgumentList.Add("--site");
        start.ArgumentList.Add(options.Site.ToString());
        start.Environment["SL_PREVIEW_LOG"] = LogPath();
        Process.Start(start)?.WaitForExit();
    }

    private static string LogPath()
    {
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } x
            ? x
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        Directory.CreateDirectory(cache);
        return Path.Combine(cache, "sl-md-preview.log");
    }
}
