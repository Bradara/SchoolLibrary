using Microsoft.AspNetCore.Http;
using SchoolLibrary.Extensions;

namespace SchoolLibrary.Tests.Web;

public class PracticeSeedCookieTests
{
    private static HttpContext WithCookie(string? value)
    {
        var context = new DefaultHttpContext();
        if (value != null)
        {
            context.Request.Headers.Cookie = $"{PracticeSeedCookie.Name}={value}";
        }

        return context;
    }

    private static string Written(HttpContext context)
        => context.Response.Headers.SetCookie.ToString().Split(';')[0].Split('=')[1];

    [Theory]
    [InlineData(null)]
    [InlineData("6-10")]
    [InlineData("abc.5.5-.5--3.5-x.5-99999999999.5-1-2")]
    public void Read_WithoutAValidEntryForTheQuiz_IsNull(string? cookie)
    {
        Assert.Null(PracticeSeedCookie.Read(WithCookie(cookie).Request, 5));
    }

    [Fact]
    public void Read_FindsTheSeedOfTheQuiz()
    {
        Assert.Equal(42, PracticeSeedCookie.Read(WithCookie("6-10.junk.5-42").Request, 5));
    }

    [Fact]
    public void Remember_ReplacesTheQuizsSeed_AndKeepsTheOthers()
    {
        var context = WithCookie("6-10.5-42");

        PracticeSeedCookie.Remember(context, 5, 7);

        Assert.Equal("5-7.6-10", Written(context));
    }

    [Fact]
    public void Remember_KeepsAtMostTheLimit_DroppingTheOldest()
    {
        var context = WithCookie(string.Join('.', Enumerable.Range(1, PracticeSeedCookie.MaxQuizzes).Select(i => $"{i}-1")));

        PracticeSeedCookie.Remember(context, 100, 7);

        var entries = Written(context).Split('.');
        Assert.Equal(PracticeSeedCookie.MaxQuizzes, entries.Length);
        Assert.Equal("100-7", entries[0]);
        Assert.DoesNotContain($"{PracticeSeedCookie.MaxQuizzes}-1", entries);
    }
}
