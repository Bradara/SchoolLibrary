using SchoolLibrary.MdPreview;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Tools;

public class PreviewOptionsTests
{
    [Fact]
    public void Parse_FileOnly_UsesTheDefaults()
    {
        var options = PreviewOptions.Parse(["doc.md"], out var error);

        Assert.Null(error);
        Assert.Equal("doc.md", options!.File);
        Assert.Equal(PreviewOptions.DefaultPort, options.Port);
        Assert.Equal(PreviewOptions.DefaultSite, options.Site);
        Assert.True(options.OpenBrowser);
        Assert.False(options.Serve);
    }

    [Fact]
    public void Parse_AllOptions()
    {
        var options = PreviewOptions.Parse(["--port", "6000", "--site", "http://localhost:5045", "--no-browser", "a.md"], out _);

        Assert.Equal(6000, options!.Port);
        Assert.Equal(new Uri("http://localhost:5045/"), options.Site);
        Assert.False(options.OpenBrowser);
    }

    [Fact]
    public void Parse_ServeNeedsNoFile()
    {
        Assert.True(PreviewOptions.Parse(["--serve"], out _)!.Serve);
    }

    [Theory]
    [InlineData]
    [InlineData("--port", "80", "a.md")]
    [InlineData("--port", "x", "a.md")]
    [InlineData("--port")]
    [InlineData("--site", "ftp://example.com", "a.md")]
    [InlineData("--site", "not a url", "a.md")]
    [InlineData("--unknown", "a.md")]
    [InlineData("a.md", "b.md")]
    public void Parse_InvalidArguments_ReturnsNullWithAReason(params string[] args)
    {
        Assert.Null(PreviewOptions.Parse(args, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}

public class LocalFilesTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "sl-preview-docs");

    [Theory]
    [InlineData("pic.png", "pic.png")]
    [InlineData("img/pic%20one.png", "img/pic one.png")]
    [InlineData("./pic.png?x=1#top", "pic.png")]
    public void Resolve_PathInsideTheFolder(string relative, string expected)
    {
        Assert.Equal(Path.GetFullPath(Path.Combine(Folder, expected)), LocalFiles.Resolve(Folder, relative));
    }

    [Theory]
    [InlineData("../secret.png")]
    [InlineData("img/../../secret.png")]
    [InlineData("%2e%2e/secret.png")]
    [InlineData("/etc/passwd")]
    [InlineData("%2Fetc%2Fpasswd")]
    [InlineData("https://example.com/a.png")]
    [InlineData("")]
    [InlineData("a\0.png")]
    public void Resolve_OutsideTheFolderOrNotRelative_IsNull(string relative)
    {
        Assert.Null(LocalFiles.Resolve(Folder, relative));
    }

    [Fact]
    public void Resolve_FolderWithTheSameStart_IsNotInside()
    {
        // "/tmp/docs-other/x.png" starts with "/tmp/docs" but is not in it
        Assert.Null(LocalFiles.Resolve(Folder, "../" + Path.GetFileName(Folder) + "-other/x.png"));
    }

    [Theory]
    [InlineData("a.PNG", "image/png")]
    [InlineData("a.jpeg", "image/jpeg")]
    [InlineData("a.svg", "image/svg+xml")]
    [InlineData("a.md", null)]
    [InlineData("a.exe", null)]
    [InlineData("a", null)]
    public void ImageType(string path, string? expected)
    {
        Assert.Equal(expected, LocalFiles.ImageType(path));
    }

    [Theory]
    [InlineData("a.md", true)]
    [InlineData("a.Markdown", true)]
    [InlineData("a.txt", false)]
    [InlineData("a.md.png", false)]
    public void IsMarkdown(string path, bool expected)
    {
        Assert.Equal(expected, LocalFiles.IsMarkdown(path));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789ABCDEF", true)]
    [InlineData("0123456789abcdef0123456789abcde", false)]
    [InlineData("0123456789abcdef-0123456789abcdef", false)]
    [InlineData("../../Account/Logout0123456789ab", false)]
    public void IsSiteImageId(string id, bool expected)
    {
        Assert.Equal(expected, LocalFiles.IsSiteImageId(id));
    }
}

public class PreviewServerHostTests
{
    [Theory]
    [InlineData("localhost:5190", true)]
    [InlineData("LOCALHOST:5190", true)]
    [InlineData("127.0.0.1:5190", true)]
    [InlineData("localhost:5191", false)]
    [InlineData("localhost", false)]
    [InlineData("evil.example:5190", false)]
    [InlineData("localhost.evil.example:5190", false)]
    [InlineData(null, false)]
    public void IsAllowedHost(string? host, bool expected)
    {
        Assert.Equal(expected, PreviewServer.IsAllowedHost(host, 5190));
    }
}

public sealed class DocumentPreviewTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sl-preview-").FullName;
    private readonly IMarkdownRenderer _renderer = new MarkdigMarkdownRenderer();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Render_UsesTheSiteRenderer()
    {
        var result = DocumentPreview.Render(_renderer, "# Заглавие\n\n$x^2$\n\n```graph\ny = x\n```", _folder);

        Assert.Contains("<h1", result.Html);
        Assert.Contains("class=\"math\"", result.Html);
        Assert.Contains("<svg", result.Html);
        Assert.Equal(0, result.GraphErrors);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Render_SortsThePictures()
    {
        File.WriteAllBytes(Path.Combine(_folder, "here.png"), [1]);
        var markdown = """
            ![a](here.png) ![b](here.png) ![c](missing.png)
            ![d](https://example.com/a.png) ![e](/Resources/Image/0123456789abcdef0123456789abcdef)
            ![f](/Account/Logout) ![g](../outside.png) ![h](notes.txt)
            """;

        var result = DocumentPreview.Render(_renderer, markdown, _folder);

        Assert.Equal(["here.png"], result.LocalImages);
        Assert.Equal(["missing.png"], result.MissingImages);
        Assert.Equal(3, result.Warnings.Count);
        Assert.Contains(result.Warnings, w => w.Contains("/Account/Logout"));
        Assert.Contains(result.Warnings, w => w.Contains("../outside.png"));
        Assert.Contains(result.Warnings, w => w.Contains("notes.txt"));
    }

    [Fact]
    public void Render_CountsGraphAndDrawingErrors()
    {
        var result = DocumentPreview.Render(_renderer, "```graph\nпарабола\n```\n\n```geometry\nА = (0; 0)\n```", _folder);

        Assert.Equal(2, result.GraphErrors);
    }

    [Fact]
    public void Render_TooLongForTheSite_Warns()
    {
        var result = DocumentPreview.Render(_renderer, new string('а', MarkdownDocument.MaxLength + 1), _folder);

        Assert.Single(result.Warnings);
        Assert.Equal(MarkdownDocument.MaxLength + 1, result.Length);
    }

    [Fact]
    public void Render_RawHtmlStaysText()
    {
        var result = DocumentPreview.Render(_renderer, "<script>alert(1)</script>", _folder);

        Assert.DoesNotContain("<script", result.Html);
    }
}

public sealed class DocumentRegistryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sl-preview-").FullName;
    private readonly DocumentRegistry _registry = new();

    public void Dispose()
    {
        _registry.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private string Write(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "# Текст");
        return path;
    }

    [Fact]
    public void Open_SameFileTwice_GivesTheSameDocument()
    {
        var path = Write("a.md");

        var first = _registry.Open(path, out _);
        var second = _registry.Open(Path.Combine(_folder, ".", "a.md"), out _);

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(first, _registry.Find(first!.Id));
        Assert.Equal("a.md", first.FileName);
        Assert.Equal(_folder, first.Folder);
    }

    [Fact]
    public void Open_DifferentFiles_GetDifferentIds()
    {
        var a = _registry.Open(Write("a.md"), out _);
        var b = _registry.Open(Write("b.markdown"), out _);

        Assert.NotEqual(a!.Id, b!.Id);
        Assert.Equal(2, _registry.All.Count);
    }

    [Fact]
    public void Open_NotMarkdown_IsRefused()
    {
        Assert.Null(_registry.Open(Write("a.txt"), out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Open_MissingFile_IsRefused()
    {
        Assert.Null(_registry.Open(Path.Combine(_folder, "none.md"), out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void IsRelevant_TheDocumentAndPictures()
    {
        var document = _registry.Open(Write("a.md"), out _)!;

        Assert.True(document.IsRelevant(document.FullPath));
        Assert.True(document.IsRelevant(Path.Combine(_folder, "pic.png")));
        Assert.False(document.IsRelevant(Path.Combine(_folder, "b.md")));
        Assert.False(document.IsRelevant(Path.Combine(_folder, "a.md.kate-swp")));
    }

    [Fact]
    public async Task SetDraft_ReplacesTheFileAndNotifiesAtOnce()
    {
        var document = _registry.Open(Write("a.md"), out _)!;
        var channel = document.Subscribe();

        document.SetDraft("# Незаписано");

        Assert.Equal("# Незаписано", document.Draft);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        Assert.True(await channel.Reader.ReadAsync(timeout.Token));

        document.SetDraft(null);
        Assert.Null(document.Draft);
    }

    [Fact]
    public void FileSaved_AfterTheDraft_DropsIt()
    {
        var document = _registry.Open(Write("a.md"), out _)!;
        var draftTime = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        document.SetDraft("текст", draftTime);

        document.FileSaved(draftTime.AddSeconds(1));

        Assert.Null(document.Draft);
    }

    [Fact]
    public void FileSaved_BeforeTheDraft_KeepsIt()
    {
        // Typed again after the save: the editor's text is newer than the file
        var document = _registry.Open(Write("a.md"), out _)!;
        var draftTime = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        document.SetDraft("по-нов текст", draftTime);

        document.FileSaved(draftTime.AddSeconds(-1));

        Assert.Equal("по-нов текст", document.Draft);
    }

    [Fact]
    public async Task Saving_TheFile_DropsAnOlderDraft()
    {
        var path = Write("a.md");
        var document = _registry.Open(path, out _)!;
        document.SetDraft("чернова", DateTime.UtcNow.AddMinutes(-1));
        var channel = document.Subscribe();

        File.WriteAllText(path, "# Записано");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await channel.Reader.ReadAsync(timeout.Token);
        Assert.Null(document.Draft);
    }

    [Fact]
    public async Task Saving_TheFile_NotifiesSubscribers()
    {
        var path = Write("a.md");
        var document = _registry.Open(path, out _)!;
        var channel = document.Subscribe();
        Assert.Equal(1, _registry.SubscriberCount);

        // As an editor saves: a new file renamed over the old one
        File.WriteAllText(path + ".tmp", "# Нов текст");
        File.Move(path + ".tmp", path, overwrite: true);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.True(await channel.Reader.ReadAsync(timeout.Token));

        document.Unsubscribe(channel);
        Assert.Equal(0, _registry.SubscriberCount);
    }
}
