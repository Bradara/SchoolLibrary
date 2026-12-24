using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Tests;

/// <summary>What the database promises about courses (the in-memory provider does not enforce it).</summary>
public class CourseModelTests
{
    private static IEntityType Entity<T>()
    {
        using var context = TestDbContextFactory.Create();
        return context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))!;
    }

    private static IForeignKey KeyTo<TDependent>(Type principal) =>
        Entity<TDependent>().GetForeignKeys().Single(k => k.PrincipalEntityType.ClrType == principal);

    private static IForeignKey KeyOf(string property) =>
        Entity<Course>().GetForeignKeys().Single(k => k.Properties.Single().Name == property);

    private static string? Check<T>(string name) =>
        Entity<T>().GetCheckConstraints().SingleOrDefault(c => c.Name == name)?.Sql;

    private static string[] Columns(IIndex index) => index.Properties.Select(p => p.Name).ToArray();

    [Fact]
    public void ANewCourse_IsPrivate_WithoutACode()
    {
        var course = new Course();

        Assert.Equal(CourseAccess.Private, course.Access);
        Assert.Null(course.EnrollCode);
        Assert.False(course.RequireApproval);
        Assert.Null(course.ArchivedOn);
    }

    [Fact]
    public void ACourse_StaysWhenItsTeacherDeletesTheAccount()
    {
        Assert.Equal(DeleteBehavior.SetNull, KeyOf(nameof(Course.OwnerId)).DeleteBehavior);
    }

    [Theory]
    [InlineData(nameof(Course.BasedOnCourseId))]
    [InlineData(nameof(Course.BasedOnOwnerId))]
    public void ACopy_StaysWhenTheOriginalOrItsAuthorIsDeleted(string property)
    {
        Assert.Equal(DeleteBehavior.SetNull, KeyOf(property).DeleteBehavior);
    }

    [Theory]
    [InlineData("CourseTopicGroups")]
    [InlineData("CourseItemGroups")]
    public void AGroupInUse_CannotBeDeleted_BecauseItsContentWouldBecomeVisibleToAll(string table)
    {
        using var context = TestDbContextFactory.Create();
        var link = context.GetService<IDesignTimeModel>().Model.FindEntityType(table)!;

        Assert.Equal(DeleteBehavior.NoAction, link.GetForeignKeys().Single(k => k.PrincipalEntityType.ClrType == typeof(CourseGroup)).DeleteBehavior);
    }

    [Fact]
    public void AGroup_HasItsOwnNameInTheCourse_AndOnlyStudents()
    {
        Assert.Contains(Entity<CourseGroup>().GetIndexes(), i => i.IsUnique
            && Columns(i).SequenceEqual(new[] { nameof(CourseGroup.CourseId), nameof(CourseGroup.Name) }));
        Assert.Equal("\"GroupId\" IS NULL OR \"Role\" = 1", Check<CourseMember>("CK_CourseMembers_GroupStudent"));
        Assert.Equal(DeleteBehavior.SetNull, KeyTo<CourseMember>(typeof(CourseGroup)).DeleteBehavior);
    }

    [Fact]
    public void ALicenseInUseByACourse_CannotBeDeleted()
    {
        Assert.Equal(DeleteBehavior.Restrict, KeyTo<Course>(typeof(License)).DeleteBehavior);
    }

    [Fact]
    public void OpenAndPublicCourses_NeedALicense()
    {
        Assert.Equal("\"Access\" = 0 OR \"LicenseId\" IS NOT NULL", Check<Course>("CK_Courses_License"));
        Assert.Equal("\"Access\" BETWEEN 0 AND 2", Check<Course>("CK_Courses_Access"));
    }

    [Fact]
    public void TheEnrollCode_IsUniqueAcrossCourses()
    {
        var index = Entity<Course>().GetIndexes().Single(i => Columns(i).SequenceEqual(new[] { nameof(Course.EnrollCode) }));

        Assert.True(index.IsUnique);
    }

    [Theory]
    [InlineData(typeof(Course))]
    [InlineData(typeof(ApplicationUser))]
    public void AMembership_GoesAwayWithTheCourseAndTheAccount(Type principal)
    {
        Assert.Equal(DeleteBehavior.Cascade, KeyTo<CourseMember>(principal).DeleteBehavior);
    }

    [Fact]
    public void AUser_IsInACourseOnce_AndOnlyAStudentCanWaitForApproval()
    {
        var unique = Assert.Single(Entity<CourseMember>().GetIndexes(), i => i.IsUnique);

        Assert.Equal(new[] { nameof(CourseMember.CourseId), nameof(CourseMember.UserId) }, Columns(unique));
        Assert.Equal("\"Status\" = 0 OR \"Role\" = 1", Check<CourseMember>("CK_CourseMembers_PendingStudent"));
        // The constraint is written with the numbers of these values
        Assert.Equal(1, (int)CourseRole.Student);
        Assert.Equal(0, (int)CourseMemberStatus.Active);
    }

    [Fact]
    public void DeletingACourse_RemovesItsTopics_AndATopicItsItems()
    {
        Assert.Equal(DeleteBehavior.Cascade, KeyTo<CourseTopic>(typeof(Course)).DeleteBehavior);
        Assert.Equal(DeleteBehavior.Cascade, KeyTo<CourseItem>(typeof(CourseTopic)).DeleteBehavior);
    }

    [Theory]
    [InlineData(typeof(Resource))]
    [InlineData(typeof(Quiz))]
    [InlineData(typeof(ExamAssignment))]
    [InlineData(typeof(Assignment))]
    public void DeletingTheTarget_RemovesTheItem_AndATargetIsOncePerTopic(Type target)
    {
        Assert.Equal(DeleteBehavior.Cascade, KeyTo<CourseItem>(target).DeleteBehavior);

        var column = target.Name + "Id";
        var index = Entity<CourseItem>().GetIndexes()
            .Single(i => Columns(i).SequenceEqual(new[] { nameof(CourseItem.TopicId), column }));
        Assert.True(index.IsUnique);
    }

    [Fact]
    public void AnItem_HasExactlyOneTarget()
    {
        var sql = Check<CourseItem>("CK_CourseItems_OneTarget");

        Assert.NotNull(sql);
        Assert.Contains("\"ResourceId\"", sql);
        Assert.Contains("\"QuizId\"", sql);
        Assert.Contains("\"ExamAssignmentId\"", sql);
        Assert.Contains("\"AssignmentId\"", sql);
        Assert.EndsWith("= 1", sql);
    }

    [Fact]
    public void PositionsStartAtOne()
    {
        Assert.Equal("\"Order\" >= 1", Check<CourseTopic>("CK_CourseTopics_Order"));
        Assert.Equal("\"Order\" >= 1", Check<CourseItem>("CK_CourseItems_Order"));
    }

    [Theory]
    [InlineData(typeof(Resource))]
    [InlineData(typeof(Quiz))]
    public void ACoursesOwnContent_KeepsTheCourseFromBeingDeletedByAccident(Type content)
    {
        var key = content == typeof(Resource) ? KeyTo<Resource>(typeof(Course)) : KeyTo<Quiz>(typeof(Course));

        Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior);
        Assert.False(key.IsRequired);
    }

    [Fact]
    public void CourseSubjectsAndGrades_HaveTheirOwnLinkTables()
    {
        using var context = TestDbContextFactory.Create();
        var model = context.GetService<IDesignTimeModel>().Model;

        Assert.NotNull(model.FindEntityType("CourseCategories"));
        Assert.NotNull(model.FindEntityType("CourseGradeLevels"));
    }

    [Fact]
    public void ALink_IsUniqueInTheCatalog_AndSeparatelyInEveryCourse()
    {
        var catalog = Entity<Resource>().GetIndexes()
            .Single(i => Columns(i).SequenceEqual(new[] { nameof(Resource.NormalizedUrl) }));
        Assert.True(catalog.IsUnique);
        Assert.Equal("\"CourseId\" IS NULL", catalog.GetFilter());

        var course = Entity<Resource>().GetIndexes()
            .Single(i => Columns(i).SequenceEqual(new[] { nameof(Resource.CourseId), nameof(Resource.NormalizedUrl) }));
        Assert.True(course.IsUnique);
        // Every row with a course must be held: an uploaded one has no link and does not clash
        Assert.True(course.GetFilter() is null or "\"NormalizedUrl\" IS NOT NULL");
    }
}
