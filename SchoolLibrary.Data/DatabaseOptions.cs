using Microsoft.EntityFrameworkCore;

namespace SchoolLibrary.Data
{
    /// <summary>How the application connects to PostgreSQL.</summary>
    public static class DatabaseOptions
    {
        /// <summary>
        /// PostgreSQL with retries (the database may start after the app in Docker) and split queries.
        /// A query that includes two collections side by side (for example the questions of an attempt
        /// with their options and the student's answers with their choices) would otherwise return the
        /// product of both as one result: thousands of rows per student, about 100 MB of memory for one
        /// exam result page. Split queries load each collection with its own query instead.
        /// </summary>
        public static DbContextOptionsBuilder UseSchoolLibraryDatabase(this DbContextOptionsBuilder options, string connectionString)
            => options.UseNpgsql(connectionString, npgsqlOptions => npgsqlOptions
                .EnableRetryOnFailure(
                    maxRetryCount: 6,
                    maxRetryDelay: TimeSpan.FromSeconds(30),
                    errorCodesToAdd: null)
                .UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
    }
}
