using System.Net;
using System.Net.Http;
using System.Text;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Resources.Pictures;

namespace SchoolLibrary.Tests.Services;

/// <summary>Pictures from Wikipedia and PhET, with fake answers of the sites.</summary>
public class ResourcePictureSourceTests
{
    private static readonly byte[] Picture = { 0xFF, 0xD8, 0xFF, 1 };

    private sealed class FakeSites : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, object> Answers { get; } = new();
        public List<string> Asked { get; } = new();

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { MaxResponseContentBufferSize = Resource.MaxPictureBytes };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Asked.Add(url);
            var answer = Answers.FirstOrDefault(a => url.Contains(a.Key)).Value ?? HttpStatusCode.NotFound;
            return Task.FromResult(answer switch
            {
                HttpStatusCode status => new HttpResponseMessage(status),
                byte[] bytes => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) },
                _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent((string)answer, Encoding.UTF8, "application/json") }
            });
        }
    }

    private readonly FakeSites _sites = new();

    private Task<FoundPicture?> WikipediaAsync(string url = "https://bg.wikipedia.org/wiki/Спарта") =>
        new WikipediaPictureSource(_sites).FindAsync(url, CancellationToken.None);

    private void Article(string license = "cc-by-sa-4.0", string shortName = "CC BY-SA 4.0", string artist = "<a href='//x'>Ана &amp; Иво</a>",
        string attribution = "", string restrictions = "", int width = 2000, string thumb = "https://upload.wikimedia.org/thumb/a/960px-A.jpg",
        string licenseUrl = "https://creativecommons.org/licenses/by-sa/4.0")
    {
        _sites.Answers["bg.wikipedia.org/w/api.php"] = """{"query":{"pages":[{"title":"Спарта","pageimage":"A_b.jpg"}]}}""";
        _sites.Answers["commons.wikimedia.org/w/api.php"] = $$$"""
            {"query":{"pages":[{"title":"File:A b.jpg","imageinfo":[{"width":{{{width}}},"thumburl":"{{{thumb}}}",
            "descriptionurl":"https://commons.wikimedia.org/wiki/File:A_b.jpg","extmetadata":{"License":{"value":"{{{license}}}"},
            "LicenseShortName":{"value":"{{{shortName}}}"},"LicenseUrl":{"value":"{{{licenseUrl}}}"},"Artist":{"value":"{{{artist}}}"},
            "Attribution":{"value":"{{{attribution}}}"},"Restrictions":{"value":"{{{restrictions}}}"} } }]}]}}
            """;
        _sites.Answers["960px-A.jpg"] = Picture;
    }

    [Fact]
    public async Task Wikipedia_GivesTheMainPicture_WithItsAuthorAndLicense()
    {
        Article();

        var found = await WikipediaAsync();

        Assert.Equal(Picture, found!.Content);
        Assert.Equal(new PictureCredit("Ана & Иво", "CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0",
            "https://commons.wikimedia.org/wiki/File:A_b.jpg"), found.Credit);
        Assert.Contains("pilicense=free", _sites.Asked[0]);
        Assert.Contains("titles=File%3AA_b.jpg", _sites.Asked[1]);
    }

    [Fact]
    public async Task Wikipedia_NamesTheAuthorAsAsked_AndSaysPublicDomainInBulgarian()
    {
        Article(attribution: "© Anil");
        Assert.Equal("© Anil", (await WikipediaAsync())!.Credit.Author);

        Article(license: "pd", shortName: "Public domain", artist: "", licenseUrl: "");
        Assert.Equal("Картинка: Wikimedia Commons, обществено достояние", (await WikipediaAsync())!.Credit.Text);

        Article(artist: new string('я', 500), licenseUrl: "javascript:alert(1)");
        var credit = (await WikipediaAsync())!.Credit;
        Assert.Equal((Resource.PictureAuthorMaxLength, null), (credit.Author.Length, credit.LicenseUrl));
    }

    [Theory]
    [InlineData("fairuse", "", "https://upload.wikimedia.org/960px-A.jpg", "Ана", 2000)]
    [InlineData("gfdl", "", "https://upload.wikimedia.org/960px-A.jpg", "Ана", 2000)]
    [InlineData("cc-by-nc-4.0", "", "https://upload.wikimedia.org/960px-A.jpg", "Ана", 2000)]
    [InlineData("cc-by-nd-4.0", "", "https://upload.wikimedia.org/960px-A.jpg", "Ана", 2000)]
    [InlineData("", "", "https://upload.wikimedia.org/960px-A.jpg", "Ана", 2000)]
    [InlineData("cc-by-4.0", "trademarked", "https://upload.wikimedia.org/960px-A.jpg", "Ана", 2000)]
    [InlineData("cc-by-4.0", "", "https://upload.wikimedia.org/960px-A.jpg", "", 2000)]
    [InlineData("cc-by-4.0", "", "https://upload.wikimedia.org/960px-A.jpg", "Ана", 60)]
    [InlineData("cc-by-4.0", "", "https://evil.example/960px-A.jpg", "Ана", 2000)]
    [InlineData("cc-by-4.0", "", "http://upload.wikimedia.org/960px-A.jpg", "Ана", 2000)]
    public async Task Wikipedia_LeavesWhatMayNotBeUsed(string license, string restrictions, string thumb, string artist, int width)
    {
        Article(license, restrictions: restrictions, thumb: thumb, artist: artist, width: width);

        Assert.Null(await WikipediaAsync());
        Assert.Equal(2, _sites.Asked.Count); // the picture itself was not downloaded
    }

    [Theory]
    [InlineData("""{"query":{"pages":[{"title":"X"}]}}""")]
    [InlineData("""{"batchcomplete":true}""")]
    public async Task Wikipedia_WithoutAPicture_IsNull(string article)
    {
        Article();
        _sites.Answers["bg.wikipedia.org/w/api.php"] = article;
        Assert.Null(await WikipediaAsync());

        // Kept by this Wikipedia only, not on Commons
        Article();
        _sites.Answers["commons.wikimedia.org/w/api.php"] = """{"query":{"pages":[{"title":"File:A","missing":true}]}}""";
        Assert.Null(await WikipediaAsync());
    }

    [Fact]
    public async Task AnOutage_IsNotTakenForAMissingPicture_ButATooLargeFileIs()
    {
        Article();
        _sites.Answers["960px-A.jpg"] = new byte[Resource.MaxPictureBytes + 1];
        Assert.Null(await WikipediaAsync());

        _sites.Answers["960px-A.jpg"] = HttpStatusCode.TooManyRequests;
        await Assert.ThrowsAsync<HttpRequestException>(() => WikipediaAsync());
        _sites.Answers["bg.wikipedia.org/w/api.php"] = "<html>";
        await Assert.ThrowsAsync<HttpRequestException>(() => WikipediaAsync());
    }

    [Theory]
    [InlineData("https://bg.wikipedia.org/wiki/%D0%A1%D0%BF%D0%B0%D1%80%D1%82%D0%B0#История", "bg.wikipedia.org", "Спарта")]
    [InlineData("https://en.m.wikipedia.org/wiki/Ancient_Rome", "en.wikipedia.org", "Ancient Rome")]
    [InlineData("https://simple.wikipedia.org/wiki/AC/DC", "simple.wikipedia.org", "AC/DC")]
    [InlineData("https://zh-min-nan.wikipedia.org/wiki/A", "zh-min-nan.wikipedia.org", "A")]
    [InlineData("https://bg.wikipedia.org/wiki/", null, null)]
    [InlineData("https://bg.wikipedia.org/wiki/A%7CB", null, null)]
    [InlineData("https://bg.wikipedia.org/w/index.php?title=A", null, null)]
    [InlineData("https://bg.wikipedia.org.evil.example/wiki/A", null, null)]
    [InlineData("https://evilwikipedia.org/wiki/A", null, null)]
    [InlineData("https://www.wikipedia.org@evil.example/wiki/A", null, null)]
    [InlineData("ftp://bg.wikipedia.org/wiki/A", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void Wikipedia_KnowsItsArticles(string? url, string? host, string? title)
    {
        var page = WikipediaPictureSource.ParsePage(url);

        Assert.Equal((host, title), (page?.Host, page?.Title));
        Assert.Equal(host != null, ResourcePictureSources.Handles(url));
    }

    [Theory]
    [InlineData("https://phet.colorado.edu/sims/html/fractions-intro/latest/fractions-intro_bg.html", "fractions-intro")]
    [InlineData("https://phet.colorado.edu/bg/simulations/density", "density")]
    [InlineData("https://phet.colorado.edu/en/simulation/density/about", "density")]
    [InlineData("https://phet.colorado.edu/bg/simulation/legacy/density", null)] // Java: other terms
    [InlineData("https://phet.colorado.edu/sims/density/density_bg.jar", null)]
    [InlineData("https://phet.colorado.edu/", null)]
    [InlineData("https://phet.colorado.edu.evil.example/bg/simulations/density", null)]
    public void Phet_KnowsItsSimulations(string url, string? name) => Assert.Equal(name, PhetPictureSource.ParseSimulation(url));

    [Fact]
    public async Task Phet_GivesTheScreenshot_WithTheWordingItAsksFor()
    {
        var source = new PhetPictureSource(_sites);
        const string url = "https://phet.colorado.edu/sims/html/density/latest/density_bg.html";
        Assert.Null(await source.FindAsync(url, CancellationToken.None));

        _sites.Answers["https://phet.colorado.edu/sims/html/density/latest/density-600.png"] = Picture;
        var found = await source.FindAsync(url, CancellationToken.None);

        Assert.Equal(Picture, found!.Content);
        Assert.Equal("Симулация на PhET Interactive Simulations, University of Colorado Boulder, с лиценз CC BY-NC 4.0 (https://phet.colorado.edu).",
            found.Credit.Text);
    }
}
