using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using SchoolLibrary.Areas.Admin.Controllers;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Middleware;
using PublicHomeController = SchoolLibrary.Controllers.HomeController;

namespace SchoolLibrary.Tests.Web;

public class SecurityTests
{
    // ---------- response headers ----------

    private static async Task<IHeaderDictionary> RunMiddlewareAsync()
    {
        var context = new DefaultHttpContext();
        var called = false;
        var middleware = new SecurityHeadersMiddleware(_ => { called = true; return Task.CompletedTask; });

        await middleware.InvokeAsync(context);

        Assert.True(called, "the rest of the pipeline must still run");
        return context.Response.Headers;
    }

    [Fact]
    public async Task Middleware_SetsTheProtectiveHeaders()
    {
        var headers = await RunMiddlewareAsync();

        Assert.Equal("nosniff", headers["X-Content-Type-Options"]);
        Assert.Equal("DENY", headers["X-Frame-Options"]);
        Assert.Equal("strict-origin-when-cross-origin", headers["Referrer-Policy"]);
        Assert.Contains("camera=()", headers["Permissions-Policy"].ToString());
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, headers["Content-Security-Policy"]);
    }

    [Fact]
    public void ContentSecurityPolicy_ForbidsFramingAndPlugins_ButDoesNotRestrictScriptsOrFrames()
    {
        var policy = SecurityHeadersMiddleware.ContentSecurityPolicy;

        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Contains("object-src 'none'", policy);
        Assert.Contains("base-uri 'self'", policy);
        Assert.Contains("form-action 'self'", policy);

        // The pages use inline scripts and show other sites in iframes: these must stay unrestricted
        Assert.DoesNotContain("default-src", policy);
        Assert.DoesNotContain("script-src", policy);
        Assert.DoesNotContain("frame-src", policy);
        Assert.DoesNotContain("child-src", policy);
    }

    [Fact]
    public async Task Middleware_ReplacesAHeaderSetEarlier()
    {
        var context = new DefaultHttpContext();
        context.Response.Headers["X-Frame-Options"] = "ALLOWALL";
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        Assert.Equal("DENY", context.Response.Headers["X-Frame-Options"]);
    }

    // ---------- conventions every controller must keep ----------

    private static readonly Assembly WebAssembly = typeof(PublicHomeController).Assembly;

    private static IEnumerable<Type> Controllers() =>
        WebAssembly.GetTypes().Where(t => typeof(Controller).IsAssignableFrom(t) && !t.IsAbstract);

    private static IEnumerable<MethodInfo> Actions(Type controller) =>
        controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName);

    private static bool Writes(MethodInfo action) =>
        action.GetCustomAttributes<HttpMethodAttribute>().Any(a => a.HttpMethods.Any(m => m != "GET" && m != "HEAD"));

    [Fact]
    public void EveryActionThatChangesData_ChecksTheAntiforgeryToken()
    {
        var unprotected = Controllers()
            .SelectMany(c => Actions(c).Where(Writes).Select(a => (Name: $"{c.Name}.{a.Name}", Action: a)))
            .Where(x => x.Action.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() == null)
            .Select(x => x.Name)
            .ToList();

        Assert.Empty(unprotected);
    }

    [Fact]
    public void TheControllersHaveActionsThatChangeData_SoTheCheckAboveIsNotEmpty()
    {
        Assert.True(Controllers().SelectMany(Actions).Count(Writes) >= 15);
    }

    [Fact]
    public void NoActionThatChangesData_IsOpenToAnonymousUsers()
    {
        var open = Controllers()
            .SelectMany(c => Actions(c).Where(Writes).Where(a => a.GetCustomAttribute<AllowAnonymousAttribute>() != null)
                .Select(a => $"{c.Name}.{a.Name}"))
            .ToList();

        Assert.Empty(open);
    }

    [Fact]
    public void EveryController_ExceptThePublicPages_RequiresASignedInUser()
    {
        // Intentionally public: the home page, and the open practice quizzes (both the list and the
        // grading, which only computes a score and writes nothing). Their write actions still check
        // the anti-forgery token (covered by the test above).
        var publicControllers = new[] { typeof(PublicHomeController), typeof(QuizzesController) };

        var open = Controllers()
            .Where(c => !publicControllers.Contains(c))
            .Where(c => c.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Count() == 0)
            .Select(c => c.Name)
            .ToList();

        Assert.Empty(open);
    }

    [Fact]
    public void EveryAdminAreaController_RequiresTheAdministratorRole()
    {
        var adminControllers = Controllers()
            .Where(c => c.Namespace == typeof(AdminController).Namespace && c != typeof(AdminController))
            .ToList();

        Assert.NotEmpty(adminControllers);
        Assert.All(adminControllers, c =>
        {
            Assert.True(typeof(AdminController).IsAssignableFrom(c), c.Name + " must derive from AdminController");
            var roles = c.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Select(a => a.Roles);
            Assert.Contains(Roles.Administrator, roles);
        });
    }

    [Fact]
    public void ResourcesThatAnonymousVisitorsMayRead_AreOnlyTheListTheDetailsTheFilesAndThePictures()
    {
        var anonymous = typeof(ResourcesController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() != null)
            .Select(m => m.Name)
            .OrderBy(n => n);

        // Download serves a public resource's file, so the preview and download work for anonymous visitors too;
        // Cover serves a public book's cover for the catalog card, with the same visibility check;
        // Image serves a picture inside a written document by the random guid of its file (like question pictures)
        Assert.Equal(new[] { "Cover", "Details", "Download", "Image", "Index" }, anonymous);
    }

    [Fact]
    public void EveryActionThatTakesAFile_LimitsTheSizeOfTheRequest()
    {
        static bool TakesFile(Type type) => typeof(IFormFile).IsAssignableFrom(type) || typeof(IEnumerable<IFormFile>).IsAssignableFrom(type);

        var actions = Controllers().SelectMany(Actions)
            .Where(a => a.GetParameters().Any(p => TakesFile(p.ParameterType)
                || (p.ParameterType.Assembly == WebAssembly && p.ParameterType.GetProperties().Any(x => TakesFile(x.PropertyType)))))
            .ToList();

        Assert.True(actions.Count >= 9, "the uploads must be found");
        Assert.Empty(actions.Where(a => a.GetCustomAttribute<RequestSizeLimitAttribute>() == null)
            .Select(a => $"{a.DeclaringType!.Name}.{a.Name}"));
    }

    [Fact]
    public void Assignments_AreForSignedInUsers_AndOnlyTheStudentsOwnWorkIsChangedWithoutTheTeacherRole()
    {
        var actions = Actions(typeof(AssignmentsController)).ToList();

        Assert.Empty(actions.Where(a => a.GetCustomAttribute<AllowAnonymousAttribute>() != null));
        // The student's actions work on their own draft; everything else that writes is the teacher's
        Assert.Equal(
            ["AddWorkFiles", "DiscardWork", "PreviewWork", "RemoveWorkFile", "SaveWork", "StartWork", "SubmitWork"],
            actions.Where(Writes).Where(a => a.GetCustomAttribute<AuthorizeAttribute>()?.Roles != Roles.Teacher)
                .Select(a => a.Name).Order());
    }

    [Fact]
    public void FilesOfStudentsWork_AreReadOnlyInTheServiceThatChecksWhoAsks()
    {
        // The rows hold the storage keys: a new place that reads them must decide who may open the file (or, like the
        // two services here, only delete it)
        var readers = Directory.EnumerateFiles(TestFiles.ServicesSource(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains(".SubmissionFiles"))
            .Select(f => Path.GetFileName(f))
            .Order();

        Assert.Equal(["AccountFilesService.cs", "SubmissionService.cs"], readers);
    }

    [Fact]
    public void PracticeQuizzes_AreOpenedOnlyThroughPracticeAccess()
    {
        // A course's own practice is open only to those who see the course. A new query that opens a practice by
        // "published practice" alone would skip that, so it must go through PracticeAccess.PractisableBy. The
        // catalog list (only quizzes without a course) and the course page (judged by the course role) are the
        // known exceptions.
        var pattern = new System.Text.RegularExpressions.Regex(@"Mode\s*==\s*QuizMode\.Practice\s*&&\s*\w+\.IsPublished");
        var offenders = Directory.EnumerateFiles(TestFiles.ServicesSource(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) is not ("PracticeAccess.cs" or "CourseService.cs"))
            .SelectMany(f => File.ReadLines(f).Select(line => (File: Path.GetFileName(f), Line: line)))
            .Where(x => pattern.IsMatch(x.Line) && !x.Line.Contains("CourseId == null"))
            .Select(x => $"{x.File}: {x.Line.Trim()}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void WhatACourseShows_IsDecidedOnlyInCourseVisibility()
    {
        // A second copy of "not hidden" would miss the next condition for showing a topic or an item
        var pattern = new System.Text.RegularExpressions.Regex(@"!\s*\w+(\.\w+)*\.IsHidden\b|\.Topic!?\.IsHidden\b|\bIsHidden\s*==|\.VisibleFrom\s*(==|!=|<|>)|(?<!\bCourse)\.Groups\.(Any|Count|All)\b");
        var offenders = Directory.EnumerateFiles(TestFiles.ServicesSource(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != "CourseVisibility.cs")
            .SelectMany(f => File.ReadLines(f).Select(line => (File: Path.GetFileName(f), Line: line)))
            .Where(x => pattern.IsMatch(x.Line))
            .Select(x => $"{x.File}: {x.Line.Trim()}")
            .ToList();

        Assert.Empty(offenders);
    }
}
