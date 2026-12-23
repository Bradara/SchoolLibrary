using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Moq;
using SchoolLibrary.Areas.Identity.Pages.Account.Manage;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Users;

namespace SchoolLibrary.Tests.Web;

/// <summary>Deleting one's own account takes the stored files of the work on assignments with it.</summary>
public class DeletePersonalDataTests
{
    private readonly ApplicationUser _user = new() { Id = "s1" };
    private readonly List<string> _steps = [];
    private readonly Mock<UserManager<ApplicationUser>> _users =
        new(Mock.Of<IUserStore<ApplicationUser>>(), null!, null!, null!, null!, null!, null!, null!, null!);
    private readonly Mock<IAccountFilesService> _files = new();
    private readonly DeletePersonalDataModel _page;

    public DeletePersonalDataTests()
    {
        _users.Setup(u => u.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(_user);
        _files.Setup(f => f.GetKeysAsync("s1")).Callback(() => _steps.Add("keys")).ReturnsAsync(["k1"]);
        _files.Setup(f => f.DeleteAsync(It.Is<IReadOnlyList<string>>(k => k.Single() == "k1")))
            .Callback(() => _steps.Add("files")).Returns(Task.CompletedTask);
        var signIn = new Mock<SignInManager<ApplicationUser>>(_users.Object, Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null!, null!, null!, null!);
        var http = new DefaultHttpContext();
        _page = new DeletePersonalDataModel(_users.Object, signIn.Object, _files.Object)
        {
            PageContext = new PageContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Mock.Of<ITempDataProvider>())
        };
    }

    private void Deletes(IdentityResult result) =>
        _users.Setup(u => u.DeleteAsync(_user)).Callback(() => _steps.Add("account")).ReturnsAsync(result);

    [Fact]
    public async Task TheFilesAreFoundBeforeTheAccountGoes_AndDeletedAfterIt()
    {
        Deletes(IdentityResult.Success);

        Assert.IsType<RedirectResult>(await _page.OnPostAsync());
        Assert.Equal(["keys", "account", "files"], _steps);
    }

    [Fact]
    public async Task WhenTheAccountStays_TheFilesStay()
    {
        Deletes(IdentityResult.Failed());
        Assert.IsType<PageResult>(await _page.OnPostAsync());

        _users.Setup(u => u.HasPasswordAsync(_user)).ReturnsAsync(true);
        _users.Setup(u => u.CheckPasswordAsync(_user, It.IsAny<string>())).ReturnsAsync(false);
        Assert.IsType<PageResult>(await _page.OnPostAsync());

        Assert.DoesNotContain("files", _steps);
    }
}
