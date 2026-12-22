using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SchoolLibrary.Services.Markdown;

namespace SchoolLibrary.MdPreview;

/// <summary>
/// The preview server. It listens on 127.0.0.1 only, answers only to "localhost"/"127.0.0.1" in the Host
/// header (a page on another site cannot reach it through DNS rebinding), opens documents only on a
/// request with a custom header (a page on another site cannot send one without a preflight that is never
/// allowed), and reads only opened Markdown files and pictures in their folders.
/// </summary>
public static class PreviewServer
{
    public const string Signature = "sl-md-preview 1";
    public const string OpenHeader = "X-SL-Preview";
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(25);
    private const long MaxSiteImageBytes = 5 * 1024 * 1024;
    private const int DocumentDraftLimit = PreviewDocument.MaxDraftLength;

    /// <summary>True when the Host header names this server on the loopback address.</summary>
    public static bool IsAllowedHost(string? host, int port) =>
        host != null
        && (string.Equals(host, $"localhost:{port}", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, $"127.0.0.1:{port}", StringComparison.Ordinal));

    public static async Task RunAsync(PreviewOptions options)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{options.Port}");
        builder.Services.AddSingleton<IMarkdownRenderer, MarkdigMarkdownRenderer>();
        builder.Services.AddSingleton<DocumentRegistry>();
        builder.Services.AddHttpClient("site", client =>
        {
            client.BaseAddress = options.Site;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Encoder =
            System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

        var app = builder.Build();
        var registry = app.Services.GetRequiredService<DocumentRegistry>();
        var lastViewer = DateTime.UtcNow;

        app.Use(async (context, next) =>
        {
            if (!IsAllowedHost(context.Request.Host.Value, options.Port))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next();
        });

        var siteRoot = Path.Combine(AppContext.BaseDirectory, "site");
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".mjs"] = "text/javascript";
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(siteRoot),
            ContentTypeProvider = types,
        });

        app.MapGet("/api/ping", () => Results.Text(Signature));

        app.MapPost("/api/open", async (HttpContext context) =>
        {
            if (!context.Request.Headers.ContainsKey(OpenHeader))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            var path = (await reader.ReadToEndAsync()).Trim();
            var document = registry.Open(path, out var error);
            return document == null ? Results.BadRequest(error) : Results.Text($"/doc/{document.Id}/");
        });

        app.MapGet("/", () => Results.Content(IndexPage(registry), "text/html; charset=utf-8"));

        app.MapGet("/doc/{id:int}/_render", async (int id, IMarkdownRenderer renderer) =>
        {
            var document = registry.Find(id);
            if (document == null)
            {
                return Results.NotFound();
            }

            var draft = document.Draft;
            string text;
            try
            {
                text = draft ?? await ReadSharedAsync(document.FullPath);
            }
            catch (IOException)
            {
                return Results.Json(new { fileName = document.FileName, path = document.FullPath, error = "Файлът не може да се прочете (изтрит или преместен?)." });
            }

            var result = DocumentPreview.Render(renderer, text, document.Folder);
            return Results.Json(new
            {
                fileName = document.FileName,
                path = document.FullPath,
                html = result.Html,
                length = result.Length,
                maxLength = result.MaxLength,
                graphErrors = result.GraphErrors,
                localImages = result.LocalImages,
                missingImages = result.MissingImages,
                warnings = result.Warnings,
                draft = draft != null,
                updated = File.GetLastWriteTime(document.FullPath).ToString("HH:mm:ss"),
            });
        });

        // The unsaved text from an editor plugin; like /api/open, only with the custom header
        app.MapPost("/doc/{id:int}/_draft", async (int id, HttpContext context) =>
        {
            var document = registry.Find(id);
            if (!context.Request.Headers.ContainsKey(OpenHeader))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (document == null)
            {
                return Results.NotFound();
            }

            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            var buffer = new char[DocumentDraftLimit + 1];
            var length = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
            if (length > DocumentDraftLimit)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            document.SetDraft(new string(buffer, 0, length));
            return Results.NoContent();
        });

        app.MapDelete("/doc/{id:int}/_draft", (int id, HttpContext context) =>
        {
            var document = registry.Find(id);
            if (!context.Request.Headers.ContainsKey(OpenHeader))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            document?.SetDraft(null);
            return document == null ? Results.NotFound() : Results.NoContent();
        });

        app.MapGet("/doc/{id:int}/_events", async (int id, HttpContext context) =>
        {
            var document = registry.Find(id);
            if (document == null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            var channel = document.Subscribe();
            try
            {
                await context.Response.WriteAsync(": connected\n\n", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                while (!context.RequestAborted.IsCancellationRequested)
                {
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
                    wait.CancelAfter(Heartbeat);
                    string message;
                    try
                    {
                        await channel.Reader.ReadAsync(wait.Token);
                        message = "event: change\ndata: 1\n\n";
                    }
                    catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
                    {
                        message = ": ping\n\n";
                    }

                    await context.Response.WriteAsync(message, context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                document.Unsubscribe(channel);
                lastViewer = DateTime.UtcNow;
            }
        });

        // The page of a document ("/doc/1/", so that relative picture addresses resolve inside it), a picture
        // next to the document, or a link to another Markdown file next to it
        app.MapGet("/doc/{id:int}/{**path}", (int id, string? path, HttpContext context) =>
        {
            var document = registry.Find(id);
            if (document != null && string.IsNullOrEmpty(path))
            {
                return context.Request.Path.Value!.EndsWith('/')
                    ? Results.File(Path.Combine(siteRoot, "preview", "index.html"), "text/html; charset=utf-8")
                    : Results.Redirect($"/doc/{id}/");
            }

            var full = document == null || path == null ? null : LocalFiles.Resolve(document.Folder, path);
            if (full == null || !File.Exists(full))
            {
                return Results.NotFound();
            }

            if (LocalFiles.IsMarkdown(full))
            {
                var other = registry.Open(full, out _);
                return other == null ? Results.NotFound() : Results.Redirect($"/doc/{other.Id}/");
            }

            var type = LocalFiles.ImageType(full);
            return type == null ? Results.NotFound() : Results.File(full, type);
        });

        // Pictures uploaded to SchoolLibrary are fetched from the site; other site addresses go to the site
        app.MapGet("/Resources/Image/{id}", async (string id, IHttpClientFactory clients, CancellationToken cancellationToken) =>
        {
            if (!LocalFiles.IsSiteImageId(id))
            {
                return Results.NotFound();
            }

            try
            {
                var client = clients.CreateClient("site");
                using var response = await client.GetAsync($"Resources/Image/{id}", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                var type = response.Content.Headers.ContentType?.MediaType;
                if (!response.IsSuccessStatusCode || type == null || !type.StartsWith("image/", StringComparison.Ordinal)
                    || type == "image/svg+xml" || response.Content.Headers.ContentLength > MaxSiteImageBytes)
                {
                    return Results.NotFound();
                }

                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                return bytes.Length > MaxSiteImageBytes ? Results.NotFound() : Results.File(bytes, type);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status502BadGateway);
            }
        });

        app.MapGet("/Resources/{**rest}", (string? rest) =>
            Results.Redirect(new Uri(options.Site, "Resources/" + rest).ToString()));

        // Stops after a while without any open page
        var lifetime = app.Lifetime;
        _ = Task.Run(async () =>
        {
            while (!lifetime.ApplicationStopping.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMinutes(1), lifetime.ApplicationStopping).ContinueWith(_ => { });
                if (registry.SubscriberCount > 0)
                {
                    lastViewer = DateTime.UtcNow;
                }
                else if (DateTime.UtcNow - lastViewer > IdleTimeout)
                {
                    lifetime.StopApplication();
                }
            }
        });

        lifetime.ApplicationStopping.Register(registry.Dispose);
        await app.RunAsync();
    }

    /// <summary>Reads a file that an editor may be writing at the same moment (a couple of retries).</summary>
    private static async Task<string> ReadSharedAsync(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return await reader.ReadToEndAsync();
            }
            catch (IOException) when (attempt < 3)
            {
                await Task.Delay(100);
            }
        }
    }

    private static string IndexPage(DocumentRegistry registry)
    {
        var html = new StringBuilder("""
            <!DOCTYPE html><html lang="bg"><head><meta charset="utf-8"><title>Преглед — SchoolLibrary</title>
            <link rel="stylesheet" href="/lib/bootstrap/dist/css/bootstrap.min.css"></head>
            <body class="container py-4"><h1 class="h4">Отворени документи</h1><ul>
            """);
        foreach (var document in registry.All)
        {
            html.Append("<li><a href=\"/doc/").Append(document.Id).Append("/\">")
                .Append(System.Net.WebUtility.HtmlEncode(document.FullPath)).Append("</a></li>");
        }

        return html.Append("</ul></body></html>").ToString();
    }
}
