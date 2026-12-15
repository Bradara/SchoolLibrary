using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace SchoolLibrary.Extensions;

/// <summary>
/// The name under which a browser keeps the answers of one practice quiz (sl-practice-store.js). A signed-in
/// student gets a name of their own, so people sharing a computer do not see each other's answers.
/// </summary>
public static class PracticeStorage
{
    public static string KeyFor(int quizId, ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        // A short hash: the user id itself does not have to stay in the browser
        return userId == null
            ? $"sl-practice-{quizId}"
            : $"sl-practice-{quizId}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(userId)))[..16]}";
    }
}
