using Microsoft.AspNetCore.Http;
using SchoolLibrary.Extensions;

namespace SchoolLibrary.Tests.Web;

public class ExamDeviceCookieTests
{
    private static HttpContext WithCookie(string? value)
    {
        var context = new DefaultHttpContext();
        if (value != null)
        {
            context.Request.Headers.Cookie = $"{ExamDeviceCookie.Name}={value}";
        }

        return context;
    }

    [Fact]
    public void Read_WithoutTheCookie_KnowsNoAttempts()
    {
        Assert.Empty(ExamDeviceCookie.Read(WithCookie(null).Request));
    }

    [Fact]
    public void Read_SkipsWhatIsNotAToken()
    {
        var token = Guid.NewGuid();

        var read = ExamDeviceCookie.Read(WithCookie($"xyz.{token:N}..{Guid.Empty:N}.{token:N}").Request);

        Assert.Equal(new[] { token }, read);
    }

    [Fact]
    public void Remember_PutsTheNewestFirst_AndKeepsAtMostTheLimit()
    {
        var old = Enumerable.Range(0, ExamDeviceCookie.MaxTokens).Select(_ => Guid.NewGuid()).ToList();
        var context = WithCookie(string.Join('.', old.Select(t => t.ToString("N"))));
        var token = Guid.NewGuid();

        ExamDeviceCookie.Remember(context, token);

        var value = context.Response.Headers.SetCookie.ToString().Split(';')[0].Split('=')[1];
        var tokens = value.Split('.');
        Assert.Equal(ExamDeviceCookie.MaxTokens, tokens.Length);
        Assert.Equal(token.ToString("N"), tokens[0]);
        Assert.DoesNotContain(old[^1].ToString("N"), tokens); // the oldest is dropped
    }
}
