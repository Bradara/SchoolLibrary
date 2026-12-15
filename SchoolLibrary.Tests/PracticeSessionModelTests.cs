using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Tests;

/// <summary>What the database promises about saved practice runs (the in-memory provider does not enforce it).</summary>
public class PracticeSessionModelTests
{
    private static IEntityType Entity<T>()
    {
        using var context = TestDbContextFactory.Create();
        return context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))!;
    }

    [Theory]
    [InlineData(typeof(ApplicationUser))]
    [InlineData(typeof(Quiz))]
    public void ASession_GoesAwayWithTheAccountAndTheQuiz(Type principal)
    {
        var key = Entity<PracticeSession>().GetForeignKeys().Single(k => k.PrincipalEntityType.ClrType == principal);

        Assert.Equal(DeleteBehavior.Cascade, key.DeleteBehavior);
    }

    [Fact]
    public void AStudent_HasOneCurrentSessionPerQuiz_AndAnyNumberOfArchivedOnes()
    {
        var unique = Assert.Single(Entity<PracticeSession>().GetIndexes(), i => i.IsUnique);

        Assert.Equal(new[] { nameof(PracticeSession.UserId), nameof(PracticeSession.QuizId) }, unique.Properties.Select(p => p.Name));
        Assert.Equal("\"ArchivedOn\" IS NULL", unique.GetFilter());
    }

    [Fact]
    public void APracticeAnswer_DoesNotKeepItsQuestionFromBeingDeleted()
    {
        var key = Entity<PracticeAnswer>().GetForeignKeys().Single(k => k.PrincipalEntityType.ClrType == typeof(Question));

        Assert.Equal(DeleteBehavior.Cascade, key.DeleteBehavior);
    }
}
