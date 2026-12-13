using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SchoolLibrary.Areas.Identity.Pages.Account;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Extensions;
using Microsoft.EntityFrameworkCore;

namespace SchoolLibrary.Tests.Web;

public class IdentityMessagesTests
{
    private static UserManager<ApplicationUser> CreateUserManager()
    {
        var services = new ServiceCollection();
        var database = Guid.NewGuid().ToString();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddIdentityCore<ApplicationUser>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddErrorDescriber<BulgarianIdentityErrorDescriber>();
        return services.BuildServiceProvider().GetRequiredService<UserManager<ApplicationUser>>();
    }

    private static ApplicationUser User(string email) =>
        new() { UserName = email, Email = email, FirstName = "Иван", LastName = "Иванов" };

    [Fact]
    public async Task WeakPassword_IsExplainedInBulgarian()
    {
        var result = await CreateUserManager().CreateAsync(User("a@example.com"), "......");

        Assert.Equal(
            new[]
            {
                "Паролата трябва да съдържа поне една главна латинска буква.",
                "Паролата трябва да съдържа поне една малка латинска буква.",
                "Паролата трябва да съдържа поне една цифра."
            },
            result.Errors.Select(e => e.Description).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TakenEmail_IsExplainedInBulgarian()
    {
        var users = CreateUserManager();
        Assert.True((await users.CreateAsync(User("a@example.com"), "Abc123!")).Succeeded);

        var result = await users.CreateAsync(User("a@example.com"), "Abc123!");

        Assert.Equal("Вече има профил с имейл „a@example.com“.", Assert.Single(result.Errors).Description);
    }

    [Theory]
    [InlineData(typeof(LoginModel.InputModel), "Въведете имейл.", "Въведете парола.")]
    [InlineData(typeof(RegisterModel.InputModel), "Въведете име.", "Въведете фамилия.", "Въведете имейл.", "Въведете парола.")]
    public void EmptyForm_HasBulgarianMessages(Type inputType, params string[] expected)
    {
        var input = Activator.CreateInstance(inputType)!;
        var results = new List<ValidationResult>();

        Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true);

        Assert.Equal(expected.Order(StringComparer.Ordinal), results.Select(r => r.ErrorMessage!).Order(StringComparer.Ordinal));
    }
}
