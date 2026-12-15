using System.Security.Claims;
using SchoolLibrary.Extensions;

namespace SchoolLibrary.Tests.Web;

public class PracticeStorageTests
{
    private static ClaimsPrincipal User(string? id)
        => new(id == null ? new ClaimsIdentity() : new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id) }, "test"));

    [Fact]
    public void KeyFor_AGuest_IsTheQuizAlone()
    {
        Assert.Equal("sl-practice-5", PracticeStorage.KeyFor(5, User(null)));
    }

    [Fact]
    public void KeyFor_ASignedInUser_IsTheirOwn_WithoutTheUserId()
    {
        var first = PracticeStorage.KeyFor(5, User("student-1"));

        Assert.Equal(first, PracticeStorage.KeyFor(5, User("student-1")));
        Assert.NotEqual(first, PracticeStorage.KeyFor(5, User("student-2")));
        Assert.StartsWith("sl-practice-5-", first);
        Assert.DoesNotContain("student-1", first);
    }
}
