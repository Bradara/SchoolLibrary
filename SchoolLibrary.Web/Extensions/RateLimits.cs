using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SchoolLibrary.Extensions
{
    /// <summary>
    /// How many requests of a kind one visitor may send in a minute. A whole class often shares one address
    /// (the school's network), so the limits per address are generous: they stop scripts that guess passwords
    /// or exam codes, flood the code server or post spam, not a class at work. Signed-in users are counted
    /// by their account, visitors by their address. A refused request gets 429 and the error page.
    /// </summary>
    public static class RateLimits
    {
        /// <summary>Signing in and registering (POST); wrong passwords also lock the account.</summary>
        public const string SignIn = "sign-in";

        /// <summary>Entering an exam code and the student's name (POST).</summary>
        public const string ExamEntry = "exam-entry";

        /// <summary>Entering a course code (POST): signed-in users only, counted by account.</summary>
        public const string CourseCode = "course-code";

        /// <summary>Running programs on the code server: checking and submitting a practice quiz, checking during an exam.</summary>
        public const string CodeRun = "code-run";

        /// <summary>Comments and reports.</summary>
        public const string Posting = "posting";

        /// <summary>Searches of the outside sources (their daily quotas are small).</summary>
        public const string ExternalSearch = "external-search";

        /// <summary>Taking the picture of a resource from its site (POST).</summary>
        public const string PictureLookup = "picture-lookup";

        /// <summary>
        /// Uploading and handing in work on an assignment, and starting a correction (it copies the files). A work has
        /// up to six files, sent one by one.
        /// </summary>
        public const string WorkFiles = "work-files";

        /// <summary>Copying a course (POST): every copy stores the files of the course again.</summary>
        public const string CourseCopy = "course-copy";

        /// <summary>Saving the draft of a work and its live preview: both follow the typing, so there are many.</summary>
        public const string WorkWriting = "work-writing";

        public const int SignInPerAddress = 30;
        public const int ExamEntryPerAddress = 120;
        public const int CourseCodesPerUser = 10;
        public const int CourseCopiesPerUser = 5;
        public const int CodeRunsPerUser = 20;
        public const int CodeRunsPerAddress = 120;
        public const int PostsPerUser = 10;
        public const int SearchesPerUser = 20;
        public const int PictureLookupsPerUser = 20;
        public const int WorkFilesPerUser = 30;
        public const int WorkWritesPerUser = 240;

        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        public static IServiceCollection AddAppRateLimiting(this IServiceCollection services)
            => services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = (context, _) =>
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Window.TotalSeconds).ToString();
                    return ValueTask.CompletedTask;
                };

                options.AddPolicy(SignIn, ForSignIn);
                options.AddPolicy(ExamEntry, ForExamEntry);
                options.AddPolicy(CourseCode, ForCourseCode);
                options.AddPolicy(CourseCopy, ForCourseCopy);
                options.AddPolicy(CodeRun, ForCodeRun);
                options.AddPolicy(Posting, ForPosting);
                options.AddPolicy(ExternalSearch, ForExternalSearch);
                options.AddPolicy(PictureLookup, ForPictureLookup);
                options.AddPolicy(WorkFiles, ForWorkFiles);
                options.AddPolicy(WorkWriting, ForWorkWriting);
            });

        public static RateLimitPartition<string> ForSignIn(HttpContext context)
            => IsPost(context) ? ByAddress(context, SignInPerAddress) : NoLimit();

        public static RateLimitPartition<string> ForExamEntry(HttpContext context)
            => IsPost(context) ? ByAddress(context, ExamEntryPerAddress) : NoLimit();

        public static RateLimitPartition<string> ForCourseCode(HttpContext context)
            => IsPost(context) ? ByUserOrAddress(context, CourseCodesPerUser) : NoLimit();

        public static RateLimitPartition<string> ForCourseCopy(HttpContext context)
            => IsPost(context) ? ByUserOrAddress(context, CourseCopiesPerUser) : NoLimit();

        public static RateLimitPartition<string> ForCodeRun(HttpContext context)
            => !IsPost(context) ? NoLimit()
                : UserId(context) != null ? ByUser(context, CodeRunsPerUser) : ByAddress(context, CodeRunsPerAddress);

        public static RateLimitPartition<string> ForPosting(HttpContext context)
            => IsPost(context) ? ByUserOrAddress(context, PostsPerUser) : NoLimit();

        public static RateLimitPartition<string> ForPictureLookup(HttpContext context)
            => IsPost(context) ? ByUserOrAddress(context, PictureLookupsPerUser) : NoLimit();

        public static RateLimitPartition<string> ForWorkFiles(HttpContext context)
            => IsPost(context) ? ByUserOrAddress(context, WorkFilesPerUser) : NoLimit();

        public static RateLimitPartition<string> ForWorkWriting(HttpContext context)
            => IsPost(context) ? ByUserOrAddress(context, WorkWritesPerUser) : NoLimit();

        // Only a search with a topic asks the outside sources; opening the empty page does not
        public static RateLimitPartition<string> ForExternalSearch(HttpContext context)
            => string.IsNullOrWhiteSpace(context.Request.Query["topic"]) ? NoLimit() : ByUserOrAddress(context, SearchesPerUser);

        private static bool IsPost(HttpContext context) => HttpMethods.IsPost(context.Request.Method);

        private static string? UserId(HttpContext context) => context.User.FindFirstValue(ClaimTypes.NameIdentifier);

        // Behind nginx this is the visitor's address (UseForwardedHeaders runs first)
        private static string Address(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        private static RateLimitPartition<string> ByUserOrAddress(HttpContext context, int permits)
            => UserId(context) != null ? ByUser(context, permits) : ByAddress(context, permits);

        private static RateLimitPartition<string> ByUser(HttpContext context, int permits)
            => PerMinute("user:" + UserId(context), permits);

        private static RateLimitPartition<string> ByAddress(HttpContext context, int permits)
            => PerMinute("ip:" + Address(context), permits);

        private static RateLimitPartition<string> PerMinute(string key, int permits)
            => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = Window,
                QueueLimit = 0
            });

        private static RateLimitPartition<string> NoLimit() => RateLimitPartition.GetNoLimiter("none");
    }
}
