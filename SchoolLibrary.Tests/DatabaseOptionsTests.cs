using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SchoolLibrary.Data;

namespace SchoolLibrary.Tests;

/// <summary>
/// The PostgreSQL settings of the application. Without split queries an exam result page loaded the product of
/// the attempt's questions and the student's answers (thousands of rows, about 100 MB for one student), and a
/// class opening its results at once used up the memory of the server.
/// </summary>
public class DatabaseOptionsTests
{
    private const string Connection = "Host=localhost;Database=test;Username=test;Password=test";

    private static RelationalOptionsExtension Extension()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSchoolLibraryDatabase(Connection)
            .Options;
        return RelationalOptionsExtension.Extract(options);
    }

    [Fact]
    public void UseSchoolLibraryDatabase_SplitsQueriesWithSeveralCollections()
    {
        Assert.Equal(QuerySplittingBehavior.SplitQuery, Extension().QuerySplittingBehavior);
    }

    [Fact]
    public void UseSchoolLibraryDatabase_RetriesOnFailure()
    {
        Assert.NotNull(Extension().ExecutionStrategyFactory);
    }

    [Fact]
    public void UseSchoolLibraryDatabase_UsesTheGivenConnectionString()
    {
        Assert.Equal(Connection, Extension().ConnectionString);
    }
}
