using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolLibrary.Areas.Identity.Pages.Account;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Extensions;

namespace SchoolLibrary.Tests.Web;

public class RateLimitTests
{
    private static HttpContext Request(string method = "POST", string address = "203.0.113.5", string? userId = null, string? query = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        if (query != null)
        {
            context.Request.QueryString = new QueryString(query);
        }

        if (userId != null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId) }, "test"));
        }

        return context;
    }

    // How many requests of one partition get through before the first is refused
    private static int Allowed(RateLimitPartition<string> partition)
    {
        using var limiter = partition.Factory(partition.PartitionKey);
        var count = 0;
        while (count < 10_000 && limiter.AttemptAcquire().IsAcquired)
        {
            count++;
        }

        return count;
    }

    public static TheoryData<string> Policies => new()
    {
        RateLimits.SignIn, RateLimits.ExamEntry, RateLimits.CodeRun, RateLimits.Posting, RateLimits.CourseCode,
        RateLimits.WorkFiles, RateLimits.WorkWriting, RateLimits.CourseCopy, RateLimits.PictureLookup
    };

    private static RateLimitPartition<string> For(string policy, HttpContext context) => policy switch
    {
        RateLimits.SignIn => RateLimits.ForSignIn(context),
        RateLimits.ExamEntry => RateLimits.ForExamEntry(context),
        RateLimits.CodeRun => RateLimits.ForCodeRun(context),
        RateLimits.Posting => RateLimits.ForPosting(context),
        RateLimits.CourseCode => RateLimits.ForCourseCode(context),
        RateLimits.CourseCopy => RateLimits.ForCourseCopy(context),
        RateLimits.PictureLookup => RateLimits.ForPictureLookup(context),
        RateLimits.WorkFiles => RateLimits.ForWorkFiles(context),
        RateLimits.WorkWriting => RateLimits.ForWorkWriting(context),
        _ => RateLimits.ForExternalSearch(context)
    };

    [Theory]
    [MemberData(nameof(Policies))]
    public void OpeningAPage_IsNeverLimited(string policy)
    {
        Assert.Equal(10_000, Allowed(For(policy, Request("GET"))));
    }

    [Fact]
    public void CourseCode_CountsTheGuessesOfOneAccount()
    {
        Assert.Equal(RateLimits.CourseCodesPerUser, Allowed(RateLimits.ForCourseCode(Request(userId: "student-1"))));
        Assert.NotEqual(RateLimits.ForCourseCode(Request(userId: "student-1")).PartitionKey,
            RateLimits.ForCourseCode(Request(userId: "student-2")).PartitionKey);
    }

    [Fact]
    public void CourseCopy_IsAFewPerTeacher()
    {
        Assert.Equal(RateLimits.CourseCopiesPerUser, Allowed(RateLimits.ForCourseCopy(Request(userId: "teacher-1"))));
    }

    [Fact]
    public void SignIn_CountsThePostsOfOneAddress()
    {
        Assert.Equal(RateLimits.SignInPerAddress, Allowed(RateLimits.ForSignIn(Request())));
        Assert.Equal(RateLimits.ForSignIn(Request()).PartitionKey, RateLimits.ForSignIn(Request()).PartitionKey);
        Assert.NotEqual(RateLimits.ForSignIn(Request()).PartitionKey, RateLimits.ForSignIn(Request(address: "198.51.100.7")).PartitionKey);
    }

    [Fact]
    public void ExamEntry_LeavesRoomForAClassOnOneNetwork()
    {
        Assert.Equal(RateLimits.ExamEntryPerAddress, Allowed(RateLimits.ForExamEntry(Request())));
        Assert.True(RateLimits.ExamEntryPerAddress >= 60, "30 students, two steps each");
    }

    [Fact]
    public void CodeRun_CountsASignedInUserByAccount_AndAVisitorByAddress()
    {
        var signedIn = RateLimits.ForCodeRun(Request(userId: "teacher-1"));
        var visitor = RateLimits.ForCodeRun(Request());

        Assert.Equal("user:teacher-1", signedIn.PartitionKey);
        Assert.Equal(RateLimits.CodeRunsPerUser, Allowed(signedIn));
        Assert.Equal("ip:203.0.113.5", visitor.PartitionKey);
        Assert.Equal(RateLimits.CodeRunsPerAddress, Allowed(visitor));
    }

    [Fact]
    public void Posting_CountsTheUser_WhereverTheyPostFrom()
    {
        var home = RateLimits.ForPosting(Request(userId: "student-1"));
        var school = RateLimits.ForPosting(Request(address: "198.51.100.7", userId: "student-1"));

        Assert.Equal(home.PartitionKey, school.PartitionKey);
        Assert.Equal(RateLimits.PostsPerUser, Allowed(home));
    }

    [Fact]
    public void ExternalSearch_CountsOnlySearchesWithATopic()
    {
        Assert.Equal(10_000, Allowed(RateLimits.ForExternalSearch(Request("GET", userId: "teacher-1"))));
        Assert.Equal(10_000, Allowed(RateLimits.ForExternalSearch(Request("GET", userId: "teacher-1", query: "?topic=%20"))));
        Assert.Equal(RateLimits.SearchesPerUser,
            Allowed(RateLimits.ForExternalSearch(Request("GET", userId: "teacher-1", query: "?topic=дроби"))));
    }

    [Fact]
    public void Work_HasRoomForEveryFileTwice_AndForAMinuteOfTyping()
    {
        Assert.Equal(RateLimits.WorkFilesPerUser, Allowed(RateLimits.ForWorkFiles(Request(userId: "student-1"))));
        Assert.True(RateLimits.WorkFilesPerUser >= 2 * SubmissionFile.MaxPerSubmission + 2);
        // At most a draft every 1.5 s and a preview every 0.5 s
        Assert.True(RateLimits.WorkWritesPerUser >= 40 + 120);
    }

    // ---------- where the limits apply ----------

    private static string? PolicyOf(MemberInfo member) => member.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName;

    private static MethodInfo Post(Type controller, string action)
        => controller.GetMethods().Single(m => m.Name == action && m.GetCustomAttribute<HttpPostAttribute>() != null);

    [Theory]
    [InlineData(typeof(QuizzesController), nameof(QuizzesController.Exam), RateLimits.ExamEntry)]
    [InlineData(typeof(QuizzesController), nameof(QuizzesController.ExamStudent), RateLimits.ExamEntry)]
    [InlineData(typeof(QuizzesController), nameof(QuizzesController.Solve), RateLimits.CodeRun)]
    [InlineData(typeof(QuizzesController), nameof(QuizzesController.CheckCode), RateLimits.CodeRun)]
    [InlineData(typeof(QuizzesController), nameof(QuizzesController.CheckExamCode), RateLimits.CodeRun)]
    [InlineData(typeof(CommentsController), nameof(CommentsController.Add), RateLimits.Posting)]
    [InlineData(typeof(CoursesController), nameof(CoursesController.Enroll), RateLimits.CourseCode)]
    [InlineData(typeof(CoursesController), nameof(CoursesController.CopyConfirmed), RateLimits.CourseCopy)]
    [InlineData(typeof(ReportsController), nameof(ReportsController.Create), RateLimits.Posting)]
    [InlineData(typeof(AssignmentsController), nameof(AssignmentsController.StartWork), RateLimits.WorkFiles)]
    [InlineData(typeof(AssignmentsController), nameof(AssignmentsController.AddWorkFiles), RateLimits.WorkFiles)]
    [InlineData(typeof(AssignmentsController), nameof(AssignmentsController.SubmitWork), RateLimits.WorkFiles)]
    [InlineData(typeof(AssignmentsController), nameof(AssignmentsController.SaveWork), RateLimits.WorkWriting)]
    [InlineData(typeof(AssignmentsController), nameof(AssignmentsController.PreviewWork), RateLimits.WorkWriting)]
    public void TheActions_HaveTheirLimit(Type controller, string action, string policy)
    {
        Assert.Equal(policy, PolicyOf(Post(controller, action)));
    }

    [Fact]
    public void TheSearchOfOutsideSources_HasItsLimit()
    {
        Assert.Equal(RateLimits.ExternalSearch, PolicyOf(typeof(DiscoveryController).GetMethod(nameof(DiscoveryController.Index))!));
    }

    [Theory]
    [InlineData(typeof(LoginModel))]
    [InlineData(typeof(RegisterModel))]
    public void SignInAndRegistration_HaveTheSignInLimit(Type page)
    {
        Assert.Equal(RateLimits.SignIn, PolicyOf(page));
    }
}
