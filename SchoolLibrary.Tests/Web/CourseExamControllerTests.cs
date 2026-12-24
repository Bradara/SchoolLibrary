using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

// A course exam: started by a signed-in student from the course, and made by a teacher in a course topic
public class CourseExamControllerTests
{
    private readonly Mock<IQuizService> _quizzes = new();
    private readonly Mock<ICourseExamService> _courseExams = new();

    private QuizzesController Student(string userId = "s1") => new QuizzesController(_quizzes.Object).WithUser(userId, Roles.Student);

    private static CourseExamEntry Entry(Guid? token = null) =>
        new(5, "Цикли", 2, "Информатика 8", 20, null, IsOpen: true, IsArchived: false, token, Submitted: false, ResultsReleased: false);

    [Fact]
    public void TheCourseExamPages_NeedASignedInUser()
    {
        foreach (var name in new[] { nameof(QuizzesController.CourseExam), nameof(QuizzesController.StartCourseExam) })
        {
            var method = typeof(QuizzesController).GetMethod(name)!;
            Assert.NotNull(method.GetCustomAttribute<AuthorizeAttribute>());
        }
    }

    [Fact]
    public async Task CourseExam_ShowsTheEntry()
    {
        var entry = Entry();
        _courseExams.Setup(s => s.GetEntryAsync(5, "s1")).ReturnsAsync(ServiceResult<CourseExamEntry>.Success(entry));

        var view = Assert.IsType<ViewResult>(await Student().CourseExam(5, _courseExams.Object));

        Assert.Same(entry, view.Model);
    }

    [Fact]
    public async Task CourseExam_SendsTheCoursesTeacher_ToTheExamsPage()
    {
        _courseExams.Setup(s => s.GetEntryAsync(5, "t1"))
            .ReturnsAsync(ServiceResult<CourseExamEntry>.Failure(ServiceError.Forbidden, CourseExamService.ForTeachersMessage));

        var redirect = Assert.IsType<RedirectToActionResult>(await Student("t1").CourseExam(5, _courseExams.Object));

        Assert.Equal(("Exams", "Details", (object?)5), (redirect.ControllerName, redirect.ActionName, redirect.RouteValues!["id"]));
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task CourseExam_Failures(ServiceError error, Type expected)
    {
        _courseExams.Setup(s => s.GetEntryAsync(5, "s1"))
            .ReturnsAsync(ServiceResult<CourseExamEntry>.Failure(error, CourseExamService.NotStudentMessage));

        Assert.IsType(expected, await Student().CourseExam(5, _courseExams.Object));
    }

    [Fact]
    public async Task StartCourseExam_GoesToTheAttempt()
    {
        var token = Guid.NewGuid();
        _courseExams.Setup(s => s.StartAsync(5, "s1")).ReturnsAsync(ServiceResult<QuizAttempt>.Success(new QuizAttempt { Token = token }));

        var redirect = Assert.IsType<RedirectToActionResult>(await Student().StartCourseExam(5, _courseExams.Object));

        Assert.Equal((nameof(QuizzesController.Take), (object?)token), (redirect.ActionName, redirect.RouteValues!["token"]));
    }

    [Fact]
    public async Task StartCourseExam_Closed_ShowsWhyOnTheEntry()
    {
        _courseExams.Setup(s => s.StartAsync(5, "s1")).ReturnsAsync(ServiceResult<QuizAttempt>.Failure(ServiceError.Conflict, "Изпитът е затворен."));
        var controller = Student();

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.StartCourseExam(5, _courseExams.Object));

        Assert.Equal(nameof(QuizzesController.CourseExam), redirect.ActionName);
        Assert.Equal("Изпитът е затворен.", controller.TempDataText("ErrorMessage"));
    }

    [Fact]
    public async Task AnotherStudentsAttempt_DoesNotOpen()
    {
        var attempt = new QuizAttempt { Token = Guid.NewGuid(), UserId = "s1", StartedOn = DateTime.UtcNow, Quiz = new Quiz { Title = "Изпит" } };
        _quizzes.Setup(s => s.GetExamAttemptAsync(attempt.Token)).ReturnsAsync(attempt);

        Assert.IsType<NotFoundResult>(await Student("s2").Take(attempt.Token));
        Assert.IsType<NotFoundResult>(await new QuizzesController(_quizzes.Object).WithUser(null).Take(attempt.Token));
        Assert.IsType<ViewResult>(await Student("s1").Take(attempt.Token));
    }

    // ---------- The teacher: Exams/Create?topic= ----------

    private readonly Mock<ISchoolClassService> _classes = new();
    private readonly Mock<IExamAssignmentService> _exams = new();
    private readonly Mock<IGradeScaleService> _scales = new();
    private readonly Mock<ICourseService> _courses = new();

    private ExamsController Teacher() =>
        new ExamsController(_classes.Object, _exams.Object, _scales.Object).WithUser("t1", Roles.Teacher);

    private void Placement() =>
        _courses.Setup(s => s.GetPlacementAsync(7, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Success(new CourseTopicPlacement(2, "Информатика 8", 7, "Цикли", "owner")));

    [Fact]
    public async Task Create_FromATopic_OffersTheCoursesQuizzes_AndTheOwnersScales()
    {
        Placement();
        _exams.Setup(s => s.GetAssignableQuizzesAsync("t1", 2)).ReturnsAsync(new List<Quiz> { new() { Id = 3, Title = "Цикли" } });
        _scales.Setup(s => s.GetForOwnerAsync("owner")).ReturnsAsync(new List<GradeScaleListItem> { new(new GradeScale { Id = 9, Name = "Строга" }, 0) });

        var model = Assert.IsType<ExamAssignFormViewModel>(Assert.IsType<ViewResult>(
            await Teacher().Create(classId: null, quizId: null, topic: 7, courses: _courses.Object)).Model);

        Assert.Equal(7, model.CourseTopicId);
        Assert.Single(model.Quizzes);
        Assert.Single(model.Scales);
        Assert.Empty(model.Classes);
        _classes.Verify(s => s.GetForOwnerAsync(It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task Create_FromATopic_MakesACourseExam_AndGoesBackToTheTopic()
    {
        Placement();
        ExamAssignmentInput? sent = null;
        _exams.Setup(s => s.CreateAsync(It.IsAny<ExamAssignmentInput>(), "t1", false))
            .Callback<ExamAssignmentInput, string, bool>((input, _, _) => sent = input)
            .ReturnsAsync(ServiceResult<ExamAssignment>.Success(new ExamAssignment { Id = 4, CourseId = 2 }));
        var vm = new ExamAssignFormViewModel { QuizId = 3, SchoolClassId = 99, CourseTopicId = 7 };

        var redirect = Assert.IsType<RedirectToActionResult>(await Teacher().Create(vm, _courses.Object));

        Assert.Equal((7, (int?)null), (sent!.CourseTopicId!.Value, sent.SchoolClassId));
        Assert.Equal(("Courses", "EditTopic", (object?)7, (object?)2),
            (redirect.ControllerName, redirect.ActionName, redirect.RouteValues!["id"], redirect.RouteValues["courseId"]));
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task Create_FromATopicTheTeacherMayNotEdit_IsRefused(ServiceError error, Type expected)
    {
        _courses.Setup(s => s.GetPlacementAsync(7, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Failure(error, "не"));

        Assert.IsType(expected, await Teacher().Create(classId: null, quizId: null, topic: 7, courses: _courses.Object));
        _exams.Verify(s => s.CreateAsync(It.IsAny<ExamAssignmentInput>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public void TheForm_AsksForAClass_OnlyForAClassExam()
    {
        var classExam = new ExamAssignFormViewModel { QuizId = 3 };
        var courseExam = new ExamAssignFormViewModel { QuizId = 3, CourseTopicId = 7 };

        Assert.Single(classExam.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(classExam)));
        Assert.Empty(courseExam.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(courseExam)));
    }
}
