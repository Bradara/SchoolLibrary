using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Tests;

/// <summary>What the database promises about assignments (the in-memory provider does not enforce it).</summary>
public class AssignmentModelTests
{
    private static IEntityType Entity<T>()
    {
        using var context = TestDbContextFactory.Create();
        return context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))!;
    }

    private static DeleteBehavior OnDelete<T>(string column) =>
        Entity<T>().GetForeignKeys().Single(k => k.Properties.Single().Name == column).DeleteBehavior;

    private static string? Check<T>(string name) =>
        Entity<T>().GetCheckConstraints().SingleOrDefault(c => c.Name == name)?.Sql;

    private static IIndex Index<T>(params string[] columns) =>
        Entity<T>().GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(columns));

    [Fact]
    public void ANewAssignment_IsOpen_AcceptsTextAndFiles_AndLateWork_WithPointsOnly()
    {
        var assignment = new Assignment();

        Assert.True(assignment.IsOpen && assignment.AcceptsText && assignment.AcceptsFiles && assignment.AllowLate);
        Assert.False(assignment.HasGrade);
        Assert.Null(assignment.DueOn);
        Assert.Equal(10, assignment.MaxPoints);
        Assert.Equal(SubmissionStatus.Draft, new AssignmentSubmission().Status);
    }

    [Fact]
    public void StudentsWork_KeepsItsAssignment_AndSoTheCourse_FromBeingDeletedByAccident()
    {
        Assert.Equal(DeleteBehavior.Restrict, OnDelete<AssignmentSubmission>(nameof(AssignmentSubmission.AssignmentId)));
        Assert.Equal(DeleteBehavior.Cascade, OnDelete<Assignment>(nameof(Assignment.CourseId)));
        Assert.Equal(DeleteBehavior.Restrict, OnDelete<Assignment>(nameof(Assignment.GradeScaleId)));
    }

    [Fact]
    public void Work_GoesWithTheStudentsAccount_AndStaysWithoutTheTeachers()
    {
        Assert.Equal(DeleteBehavior.Cascade, OnDelete<AssignmentSubmission>(nameof(AssignmentSubmission.UserId)));
        Assert.Equal(DeleteBehavior.SetNull, OnDelete<AssignmentSubmission>(nameof(AssignmentSubmission.ReviewedById)));
        Assert.Equal(DeleteBehavior.Cascade, OnDelete<SubmissionFile>(nameof(SubmissionFile.SubmissionId)));
        Assert.Equal(DeleteBehavior.Cascade, OnDelete<AssignmentFile>(nameof(AssignmentFile.AssignmentId)));
    }

    [Fact]
    public void AStudent_HasOneRowPerTry_AndOneDraft()
    {
        Assert.True(Index<AssignmentSubmission>("AssignmentId", "UserId", "Number").IsUnique);
        var draft = Index<AssignmentSubmission>("AssignmentId", "UserId");

        Assert.True(draft.IsUnique);
        Assert.Equal("\"Status\" = 0", draft.GetFilter());
    }

    [Fact]
    public void TheConstraints_UseTheNumbersOfTheStatuses()
    {
        Assert.Equal(new[] { 0, 1, 2, 3 }, new[]
        {
            (int)SubmissionStatus.Draft, (int)SubmissionStatus.Submitted, (int)SubmissionStatus.Returned, (int)SubmissionStatus.Graded
        });
        Assert.Equal("\"Status\" BETWEEN 0 AND 3", Check<AssignmentSubmission>("CK_AssignmentSubmissions_Status"));
        Assert.Equal("(\"Status\" = 0) = (\"SubmittedOn\" IS NULL)", Check<AssignmentSubmission>("CK_AssignmentSubmissions_SubmittedOn"));
        Assert.Equal("(\"Status\" = 3) = (\"Points\" IS NOT NULL)", Check<AssignmentSubmission>("CK_AssignmentSubmissions_Points"));
    }

    [Fact]
    public void AnAssignment_AcceptsSomething_AndItsPointsAreInRange()
    {
        Assert.Equal("\"AcceptsText\" OR \"AcceptsFiles\"", Check<Assignment>("CK_Assignments_Accepts"));
        Assert.Equal("\"MaxPoints\" BETWEEN 1 AND 100", Check<Assignment>("CK_Assignments_MaxPoints"));
        Assert.Equal("\"GradingMethod\" BETWEEN 0 AND 2", Check<Assignment>("CK_Assignments_GradingMethod"));
    }

    [Fact]
    public void AStudentsFile_IsAPdfOrAPhoto_WithinTheLimits()
    {
        Assert.Equal("\"ContentType\" IN ('application/pdf', 'image/png', 'image/jpeg', 'image/webp')",
            Check<SubmissionFile>("CK_SubmissionFiles_ContentType"));
        Assert.Equal("\"Order\" BETWEEN 1 AND 6", Check<SubmissionFile>("CK_SubmissionFiles_Order"));
        Assert.Equal("\"SizeBytes\" BETWEEN 1 AND 10485760", Check<SubmissionFile>("CK_SubmissionFiles_Size"));
        Assert.True(Index<SubmissionFile>("StorageKey").IsUnique);
        Assert.True(Index<AssignmentFile>("StorageKey").IsUnique);
    }
}
