using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }



        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // Deleting a user keeps their resources (OwnerId becomes NULL)
            builder.Entity<Resource>()
                .HasOne(r => r.Owner)
                .WithMany()
                .HasForeignKey(r => r.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);

            // One row per user and resource; removing either removes the favorites that point to it
            builder.Entity<Favorite>()
                .HasKey(f => new { f.UserId, f.ResourceId });

            builder.Entity<Favorite>()
                .HasOne(f => f.User)
                .WithMany()
                .HasForeignKey(f => f.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Favorite>()
                .HasOne(f => f.Resource)
                .WithMany()
                .HasForeignKey(f => f.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // Reading positions: one per user and book, removed with either of them
            builder.Entity<ReadingPosition>()
                .HasKey(p => new { p.UserId, p.ResourceId });

            builder.Entity<ReadingPosition>()
                .HasOne(p => p.User)
                .WithMany()
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ReadingPosition>()
                .HasOne(p => p.Resource)
                .WithMany()
                .HasForeignKey(p => p.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // The books of one user are read newest first (and the oldest ones are forgotten)
            builder.Entity<ReadingPosition>()
                .HasIndex(p => new { p.UserId, p.UpdatedOn });

            builder.Entity<ReadingPosition>()
                .ToTable(t => t.HasCheckConstraint("CK_ReadingPositions_Percent", "\"Percent\" BETWEEN 0 AND 100"));

            // Bookmarks: removed with the book and with the account; one per place in a book
            builder.Entity<Bookmark>()
                .HasOne(b => b.User)
                .WithMany()
                .HasForeignKey(b => b.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Bookmark>()
                .HasOne(b => b.Resource)
                .WithMany()
                .HasForeignKey(b => b.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Bookmark>()
                .HasIndex(b => new { b.UserId, b.ResourceId, b.Cfi })
                .IsUnique();

            builder.Entity<Bookmark>()
                .ToTable(t => t.HasCheckConstraint("CK_Bookmarks_Percent", "\"Percent\" BETWEEN 0 AND 100"));

            // Highlights and notes: removed with the book and with the account; one per passage
            builder.Entity<Highlight>()
                .HasOne(h => h.User)
                .WithMany()
                .HasForeignKey(h => h.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Highlight>()
                .HasOne(h => h.Resource)
                .WithMany()
                .HasForeignKey(h => h.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Highlight>()
                .HasIndex(h => new { h.UserId, h.ResourceId, h.Cfi })
                .IsUnique();

            builder.Entity<Highlight>()
                .ToTable(t =>
                {
                    t.HasCheckConstraint("CK_Highlights_Percent", "\"Percent\" BETWEEN 0 AND 100");
                    t.HasCheckConstraint("CK_Highlights_Color", "\"Color\" IN ('yellow', 'green', 'blue', 'pink')");
                });

            // Comments go away with their resource and with their author's account
            builder.Entity<Comment>()
                .HasOne(c => c.Resource)
                .WithMany()
                .HasForeignKey(c => c.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Comment>()
                .HasOne(c => c.Author)
                .WithMany()
                .HasForeignKey(c => c.AuthorId)
                .OnDelete(DeleteBehavior.Cascade);

            // The comments of one resource are always read newest first
            builder.Entity<Comment>()
                .HasIndex(c => new { c.ResourceId, c.CreatedOn });

            // A report outlives what it reports and who sent it: the links become NULL, the texts stay
            builder.Entity<Report>()
                .HasOne(r => r.Resource)
                .WithMany()
                .HasForeignKey(r => r.ResourceId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<Report>()
                .HasOne(r => r.Comment)
                .WithMany()
                .HasForeignKey(r => r.CommentId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<Report>()
                .HasOne(r => r.Reporter)
                .WithMany()
                .HasForeignKey(r => r.ReporterId)
                .OnDelete(DeleteBehavior.SetNull);

            // The moderation list: filtered by status, newest first
            builder.Entity<Report>()
                .HasIndex(r => new { r.Status, r.CreatedOn });

            // One resource per link in the catalog, and one per link in every course: a course's own material does
            // not take the link away from the catalog or from another course. PostgreSQL allows several NULLs in a
            // unique index, so uploads and resources that were not backfilled yet do not clash
            builder.Entity<Resource>()
                .HasIndex(r => r.NormalizedUrl)
                .IsUnique()
                .HasFilter("\"CourseId\" IS NULL");

            // The catalog's rows have no course and are not held by this index (a NULL never equals another NULL)
            builder.Entity<Resource>()
                .HasIndex(r => new { r.CourseId, r.NormalizedUrl })
                .IsUnique();

            // The icon and the color go into a class attribute and an inline CSS variable:
            // the database accepts only their safe shape, the service accepts only the closed lists
            builder.Entity<Category>()
                .ToTable(t =>
                {
                    t.HasCheckConstraint("CK_Categories_Icon", $"\"Icon\" ~ '{SubjectAppearance.IconPattern}'");
                    t.HasCheckConstraint("CK_Categories_Color", $"\"Color\" ~ '{SubjectAppearance.ColorPattern}'");
                });

            // Only the known audience flags (Guests | Students | Parents | Teachers)
            builder.Entity<Resource>()
                .ToTable(t => t.HasCheckConstraint("CK_Resources_Audience", "\"Audience\" BETWEEN 0 AND 15"));

            // A license in use cannot be deleted
            builder.Entity<Resource>()
                .HasOne(r => r.License)
                .WithMany()
                .HasForeignKey(r => r.LicenseId)
                .OnDelete(DeleteBehavior.Restrict);

            // Two licenses with the same name would be confusing in the drop-down
            builder.Entity<License>()
                .HasIndex(l => l.Name)
                .IsUnique();

            builder.Entity<OnlineLibrary>()
                .HasIndex(l => l.Name)
                .IsUnique();

            // An uploaded resource has exactly one file; deleting the resource deletes the file row.
            // The stored bytes are removed separately by the service.
            builder.Entity<ResourceFile>()
                .HasOne(f => f.Resource)
                .WithOne(r => r.File)
                .HasForeignKey<ResourceFile>(f => f.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // Pictures in written documents: kept when the uploader's profile is deleted (the documents stay);
            // one row per stored key; the owner index counts the uploads of a day
            builder.Entity<DocumentImage>()
                .HasOne(i => i.Owner)
                .WithMany()
                .HasForeignKey(i => i.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<DocumentImage>()
                .HasIndex(i => i.StorageKey)
                .IsUnique();

            builder.Entity<DocumentImage>()
                .HasIndex(i => new { i.OwnerId, i.UploadedOn });

            builder.Entity<DocumentImage>()
                .ToTable(t =>
                {
                    t.HasCheckConstraint("CK_DocumentImages_Size", $"\"SizeBytes\" BETWEEN 1 AND {DocumentImage.MaxSizeBytes}");
                    t.HasCheckConstraint("CK_DocumentImages_ContentType",
                        "\"ContentType\" IN ('image/png', 'image/jpeg', 'image/gif', 'image/webp')");
                });

            // One row per stored key; the hash index finds a file already uploaded
            builder.Entity<ResourceFile>()
                .HasIndex(f => f.StorageKey)
                .IsUnique();

            builder.Entity<ResourceFile>()
                .HasIndex(f => f.Sha256);

            // A cover has both a key and a picture type, or neither; only the picture types the upload recognizes
            builder.Entity<ResourceFile>()
                .HasIndex(f => f.CoverKey)
                .IsUnique();

            builder.Entity<ResourceFile>()
                .ToTable(t =>
                {
                    t.HasCheckConstraint("CK_ResourceFiles_Cover", "(\"CoverKey\" IS NULL) = (\"CoverContentType\" IS NULL)");
                    t.HasCheckConstraint("CK_ResourceFiles_CoverContentType",
                        "\"CoverContentType\" IN ('image/png', 'image/jpeg', 'image/gif', 'image/webp')");
                });

            builder.Entity<ResourceVideo>()
                .HasOne(v => v.Resource)
                .WithOne(r => r.Video)
                .HasForeignKey<ResourceVideo>(v => v.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // The picture a teacher chose for a card: the same rules as for a cover
            builder.Entity<Resource>()
                .HasIndex(r => r.PictureKey)
                .IsUnique();

            builder.Entity<Resource>()
                .ToTable(t =>
                {
                    t.HasCheckConstraint("CK_Resources_Picture", "(\"PictureKey\" IS NULL) = (\"PictureContentType\" IS NULL)");
                    t.HasCheckConstraint("CK_Resources_PictureContentType",
                        "\"PictureContentType\" IN ('image/png', 'image/jpeg', 'image/webp')");
                    // A picture from another site is never kept without its author and license
                    t.HasCheckConstraint("CK_Resources_PictureCredit",
                        "(\"PictureSourceUrl\" IS NULL AND \"PictureAuthor\" IS NULL AND \"PictureLicense\" IS NULL AND \"PictureLicenseUrl\" IS NULL)"
                        + " OR (\"PictureKey\" IS NOT NULL AND \"PictureSourceUrl\" IS NOT NULL AND \"PictureAuthor\" IS NOT NULL AND \"PictureLicense\" IS NOT NULL)");
                });

            // ---------- Quizzes ----------

            // Deleting a teacher keeps their quizzes (OwnerId becomes NULL, like resources)
            builder.Entity<Quiz>()
                .HasOne(q => q.Owner)
                .WithMany()
                .HasForeignKey(q => q.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);

            // A lesson's steps: deleting the lesson or the linked item removes the step.
            // Exactly one target per step, each target at most once per lesson
            builder.Entity<LessonItem>(item =>
            {
                item.HasOne(i => i.Lesson)
                    .WithMany(r => r.Steps)
                    .HasForeignKey(i => i.LessonId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasOne(i => i.Resource)
                    .WithMany()
                    .HasForeignKey(i => i.ResourceId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasOne(i => i.Quiz)
                    .WithMany()
                    .HasForeignKey(i => i.QuizId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasOne(i => i.ExamAssignment)
                    .WithMany()
                    .HasForeignKey(i => i.ExamAssignmentId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasIndex(i => new { i.LessonId, i.Order });
                item.HasIndex(i => new { i.LessonId, i.ResourceId }).IsUnique();
                item.HasIndex(i => new { i.LessonId, i.QuizId }).IsUnique();
                item.HasIndex(i => new { i.LessonId, i.ExamAssignmentId }).IsUnique();
                item.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_LessonItems_OneTarget",
                        "(CASE WHEN \"ResourceId\" IS NULL THEN 0 ELSE 1 END"
                        + " + CASE WHEN \"QuizId\" IS NULL THEN 0 ELSE 1 END"
                        + " + CASE WHEN \"ExamAssignmentId\" IS NULL THEN 0 ELSE 1 END) = 1");
                    t.HasCheckConstraint("CK_LessonItems_NotSelf", "\"ResourceId\" IS NULL OR \"ResourceId\" <> \"LessonId\"");
                    t.HasCheckConstraint("CK_LessonItems_Order", "\"Order\" >= 1");
                });
            });

            // One exam per code. PostgreSQL allows several NULLs in a unique index, so practice
            // quizzes (Code = NULL) do not clash
            builder.Entity<Quiz>()
                .HasIndex(q => q.Code)
                .IsUnique();

            // Listing: practice vs exam, published first
            builder.Entity<Quiz>()
                .HasIndex(q => new { q.Mode, q.IsPublished });

            // The text format is one of the known values (plain text or Markdown)
            builder.Entity<Question>()
                .ToTable(t => t.HasCheckConstraint("CK_Questions_TextFormat", "\"TextFormat\" IN (0, 1)"));

            // A quiz owns its questions, a question owns its options: deleting the parent removes them
            builder.Entity<Question>()
                .HasOne(q => q.Quiz)
                .WithMany(z => z.Questions)
                .HasForeignKey(q => q.QuizId)
                .OnDelete(DeleteBehavior.Cascade);

            // A question is filed in a section (bank topic); a section cannot be deleted while it holds
            // questions (enforced in the service and by Restrict here)
            builder.Entity<Question>()
                .HasOne(q => q.Section)
                .WithMany(s => s.Questions)
                .HasForeignKey(q => q.SectionId)
                .OnDelete(DeleteBehavior.Restrict);

            // Deleting a teacher keeps their sections (OwnerId becomes NULL, like quizzes)
            builder.Entity<Section>()
                .HasOne(s => s.Owner)
                .WithMany()
                .HasForeignKey(s => s.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);

            // The subjects and grades of a bank section (many-to-many, without a navigation back from the
            // subject or the grade); deleting either side removes only the link
            builder.Entity<Section>()
                .HasMany(s => s.Categories)
                .WithMany()
                .UsingEntity("SectionCategories");

            builder.Entity<Section>()
                .HasMany(s => s.GradeLevels)
                .WithMany()
                .UsingEntity("SectionGradeLevels");

            // Sections form a tree; a section cannot be deleted while it has subsections (enforced in
            // the service and by Restrict here)
            builder.Entity<Section>()
                .HasOne(s => s.Parent)
                .WithMany(s => s.Children)
                .HasForeignKey(s => s.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<AnswerOption>()
                .HasOne(o => o.Question)
                .WithMany(q => q.Options)
                .HasForeignKey(o => o.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);

            // A percentage from -100 to 100 with two decimals (Moodle uses values such as 33.33333)
            builder.Entity<AnswerOption>()
                .Property(o => o.Fraction)
                .HasPrecision(5, 2);

            // Room for both large values and small tolerances such as 0.000001
            builder.Entity<AnswerOption>()
                .Property(o => o.Tolerance)
                .HasPrecision(18, 6);

            // The background checker looks for the code answers that still wait to be run
            builder.Entity<AttemptAnswer>()
                .HasIndex(a => a.CodeCheckPending);

            // The checks belong to the attempt; a checked question cannot be deleted (like an answered one)
            builder.Entity<CodeCheck>()
                .HasOne(c => c.Attempt)
                .WithMany(a => a.CodeChecks)
                .HasForeignKey(c => c.AttemptId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<CodeCheck>()
                .HasOne(c => c.Question)
                .WithMany()
                .HasForeignKey(c => c.QuestionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<CodeCheck>()
                .HasIndex(c => new { c.AttemptId, c.QuestionId });

            // A code question owns its test cases
            builder.Entity<CodeTestCase>()
                .HasOne(t => t.Question)
                .WithMany(q => q.TestCases)
                .HasForeignKey(t => t.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<CodeTestCase>()
                .Property(t => t.Weight)
                .HasPrecision(7, 2);

            // A question owns its pictures; the stored bytes are removed separately by the service.
            // Copies of a question may share a stored file, so the key is not unique.
            builder.Entity<QuestionImage>()
                .HasOne(i => i.Question)
                .WithMany(q => q.Images)
                .HasForeignKey(i => i.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<QuestionImage>()
                .HasIndex(i => new { i.QuestionId, i.Number })
                .IsUnique();

            // A question is shown with its pictures everywhere (solving, results, the bank), so they are
            // loaded with it; projections and counts are not affected
            builder.Entity<Question>()
                .Navigation(q => q.Images)
                .AutoInclude();

            builder.Entity<QuestionImage>()
                .HasIndex(i => i.StorageKey);

            builder.Entity<QuestionImage>()
                .ToTable(t =>
                {
                    t.HasCheckConstraint("CK_QuestionImages_Number", $"\"Number\" BETWEEN 1 AND {QuestionImage.MaxPerQuestion}");
                    t.HasCheckConstraint("CK_QuestionImages_Size", $"\"SizeBytes\" BETWEEN 1 AND {QuestionImage.MaxSizeBytes}");
                    t.HasCheckConstraint("CK_QuestionImages_ContentType",
                        "\"ContentType\" IN ('image/png', 'image/jpeg', 'image/gif', 'image/webp')");
                });

            // A quiz owns its composition items; a referenced bank question or section is kept (Restrict)
            builder.Entity<QuizItem>()
                .HasOne(i => i.Quiz)
                .WithMany(q => q.Items)
                .HasForeignKey(i => i.QuizId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<QuizItem>()
                .HasOne(i => i.Question)
                .WithMany()
                .HasForeignKey(i => i.QuestionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<QuizItem>()
                .HasOne(i => i.Section)
                .WithMany()
                .HasForeignKey(i => i.SectionId)
                .OnDelete(DeleteBehavior.Restrict);

            // Deleting a quiz removes its attempts; an attempt removes its answers
            builder.Entity<QuizAttempt>()
                .HasOne(a => a.Quiz)
                .WithMany()
                .HasForeignKey(a => a.QuizId)
                .OnDelete(DeleteBehavior.Cascade);

            // An attempt owns its question snapshot; the referenced question is kept (Restrict)
            builder.Entity<AttemptQuestion>()
                .HasOne(aq => aq.Attempt)
                .WithMany(a => a.Questions)
                .HasForeignKey(aq => aq.AttemptId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<AttemptQuestion>()
                .HasOne(aq => aq.Question)
                .WithMany()
                .HasForeignKey(aq => aq.QuestionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<AttemptAnswer>()
                .HasOne(a => a.Attempt)
                .WithMany(t => t.Answers)
                .HasForeignKey(a => a.AttemptId)
                .OnDelete(DeleteBehavior.Cascade);

            // An answer points at a question and the chosen option without cascading from them, so
            // these are the only paths that delete answer rows (avoids multiple cascade paths)
            builder.Entity<AttemptAnswer>()
                .HasOne(a => a.Question)
                .WithMany()
                .HasForeignKey(a => a.QuestionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<AttemptAnswer>()
                .HasOne(a => a.SelectedOption)
                .WithMany()
                .HasForeignKey(a => a.SelectedOptionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<AttemptAnswer>()
                .Property(a => a.AwardedPoints)
                .HasPrecision(7, 2);

            // The teacher's points: never negative (the upper limit is the question's points, checked in the service)
            builder.Entity<AttemptAnswer>()
                .Property(a => a.ManualPoints)
                .HasPrecision(7, 2);

            builder.Entity<AttemptAnswer>()
                .ToTable(t => t.HasCheckConstraint("CK_AttemptAnswers_ManualPoints", "\"ManualPoints\" IS NULL OR \"ManualPoints\" >= 0"));

            // The parts of an answer go with it; the options they refer to are kept (Restrict),
            // like SelectedOption above
            builder.Entity<AttemptAnswerChoice>()
                .HasOne(c => c.AttemptAnswer)
                .WithMany(a => a.Choices)
                .HasForeignKey(c => c.AttemptAnswerId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<AttemptAnswerChoice>()
                .HasOne(c => c.Option)
                .WithMany()
                .HasForeignKey(c => c.OptionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<AttemptAnswerChoice>()
                .HasOne(c => c.MatchedOption)
                .WithMany()
                .HasForeignKey(c => c.MatchedOptionId)
                .OnDelete(DeleteBehavior.Restrict);

            // An option appears at most once in an answer
            builder.Entity<AttemptAnswerChoice>()
                .HasIndex(c => new { c.AttemptAnswerId, c.OptionId })
                .IsUnique();

            // Points can be fractional (partial credit); two decimals are enough for display and grading
            builder.Entity<QuizAttempt>()
                .Property(a => a.Score)
                .HasPrecision(7, 2);

            builder.Entity<QuizAttempt>()
                .Property(a => a.MaxScore)
                .HasPrecision(7, 2);

            // Teacher review: the attempts of one quiz, newest submission first
            builder.Entity<QuizAttempt>()
                .HasIndex(a => new { a.QuizId, a.SubmittedOn });

            // An attempt is addressed by its token in the exam URLs
            builder.Entity<QuizAttempt>()
                .HasIndex(a => a.Token)
                .IsUnique();

            builder.Entity<QuizAttempt>()
                .ToTable(t => t.HasCheckConstraint("CK_QuizAttempts_SubmittedBy", "\"SubmittedBy\" BETWEEN 0 AND 2"));

            // ---------- Saved practice runs ----------

            // A student's practice runs go away with the account and with the quiz
            builder.Entity<PracticeSession>()
                .HasOne(s => s.User)
                .WithMany()
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<PracticeSession>()
                .HasOne(s => s.Quiz)
                .WithMany()
                .HasForeignKey(s => s.QuizId)
                .OnDelete(DeleteBehavior.Cascade);

            // One current (not archived) run per student and quiz, even when two pages start it at once
            builder.Entity<PracticeSession>()
                .HasIndex(s => new { s.UserId, s.QuizId })
                .HasDatabaseName("IX_PracticeSessions_Current")
                .HasFilter("\"ArchivedOn\" IS NULL")
                .IsUnique();

            // The student's history of a quiz, and the submitted runs of a quiz for the summary of its questions
            builder.Entity<PracticeSession>()
                .HasIndex(s => new { s.UserId, s.QuizId, s.StartedOn });

            builder.Entity<PracticeSession>()
                .HasIndex(s => new { s.QuizId, s.SubmittedOn });

            builder.Entity<PracticeSession>(session =>
            {
                session.Property(s => s.Score).HasPrecision(7, 2);
                session.Property(s => s.MaxScore).HasPrecision(7, 2);
                session.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_PracticeSessions_Kind", "\"Kind\" BETWEEN 0 AND 1");
                    t.HasCheckConstraint("CK_PracticeSessions_Score", "\"Score\" >= 0 AND \"Score\" <= \"MaxScore\"");
                });
            });

            builder.Entity<PracticeAnswer>()
                .HasOne(a => a.Session)
                .WithMany(s => s.Questions)
                .HasForeignKey(a => a.SessionId)
                .OnDelete(DeleteBehavior.Cascade);

            // Unlike an exam answer, a practice answer never keeps the teacher from deleting the question
            builder.Entity<PracticeAnswer>()
                .HasOne(a => a.Question)
                .WithMany()
                .HasForeignKey(a => a.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<PracticeAnswer>()
                .HasIndex(a => new { a.SessionId, a.QuestionId })
                .IsUnique();

            builder.Entity<PracticeAnswer>(answer =>
            {
                answer.Property(a => a.AwardedPoints).HasPrecision(7, 2);
                answer.Property(a => a.MaxPoints).HasPrecision(7, 2);
                answer.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_PracticeAnswers_Points", "\"AwardedPoints\" >= 0 AND \"AwardedPoints\" <= \"MaxPoints\"");
                    t.HasCheckConstraint("CK_PracticeAnswers_WrongChecks", "\"WrongChecks\" >= 0");
                });
            });

            // ---------- Classes and class exams ----------

            // Deleting a teacher keeps their classes (OwnerId becomes NULL, like quizzes)
            builder.Entity<SchoolClass>()
                .HasOne(c => c.Owner)
                .WithMany()
                .HasForeignKey(c => c.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);

            // A teacher cannot have two classes with the same name
            builder.Entity<SchoolClass>()
                .HasIndex(c => new { c.OwnerId, c.Name })
                .IsUnique();

            // Deleting a class or the quiz removes its exams; an exam removes its attempts
            builder.Entity<ExamAssignment>()
                .HasOne(e => e.SchoolClass)
                .WithMany(c => c.Exams)
                .HasForeignKey(e => e.SchoolClassId)
                .OnDelete(DeleteBehavior.Cascade);

            // A course exam goes with its course (the service refuses to delete a course whose exams have attempts)
            builder.Entity<ExamAssignment>()
                .HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            // An exam is for a class or for a course, never both or neither
            builder.Entity<ExamAssignment>()
                .ToTable(t => t.HasCheckConstraint("CK_ExamAssignments_Target",
                    "(CASE WHEN \"SchoolClassId\" IS NULL THEN 0 ELSE 1 END"
                    + " + CASE WHEN \"CourseId\" IS NULL THEN 0 ELSE 1 END) = 1"));

            // Who an exam is for is always shown with it (its name, and the teacher whose scales it uses)
            builder.Entity<ExamAssignment>().Navigation(e => e.SchoolClass).AutoInclude();
            builder.Entity<ExamAssignment>().Navigation(e => e.Course).AutoInclude();

            builder.Entity<ExamAssignment>()
                .HasOne(e => e.Quiz)
                .WithMany()
                .HasForeignKey(e => e.QuizId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ExamAssignment>()
                .HasIndex(e => e.Code)
                .IsUnique();

            // A scale in use cannot be deleted (the service says which exams use it)
            builder.Entity<ExamAssignment>()
                .HasOne(e => e.GradeScale)
                .WithMany(s => s.Exams)
                .HasForeignKey(e => e.GradeScaleId)
                .OnDelete(DeleteBehavior.Restrict);

            // An exam always comes with its scale, so a grade is never computed with the system scale by mistake
            builder.Entity<ExamAssignment>()
                .Navigation(e => e.GradeScale)
                .AutoInclude();

            builder.Entity<ExamAssignment>()
                .ToTable(t => t.HasCheckConstraint("CK_ExamAssignments_GradingMethod", "\"GradingMethod\" BETWEEN 0 AND 2"));

            // A teacher's grade scales: unique names, thresholds within 0–100 and rising (3 < 4 < 5 < 6)
            builder.Entity<GradeScale>()
                .HasOne(s => s.Owner)
                .WithMany()
                .HasForeignKey(s => s.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<GradeScale>()
                .HasIndex(s => new { s.OwnerId, s.Name })
                .IsUnique();

            builder.Entity<GradeScale>(scale =>
            {
                scale.Property(s => s.Three).HasPrecision(5, 2);
                scale.Property(s => s.Four).HasPrecision(5, 2);
                scale.Property(s => s.Five).HasPrecision(5, 2);
                scale.Property(s => s.Six).HasPrecision(5, 2);
                scale.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_GradeScales_Range", "\"Three\" >= 0 AND \"Six\" <= 100");
                    t.HasCheckConstraint("CK_GradeScales_Rising", "\"Three\" < \"Four\" AND \"Four\" < \"Five\" AND \"Five\" < \"Six\"");
                });
            });

            builder.Entity<QuizAttempt>()
                .HasOne(a => a.ExamAssignment)
                .WithMany(e => e.Attempts)
                .HasForeignKey(a => a.ExamAssignmentId)
                .OnDelete(DeleteBehavior.Cascade);

            // One attempt per number in a class exam. Quiz-mode attempts have ExamAssignmentId = NULL,
            // and PostgreSQL lets NULLs repeat in a unique index, so they do not clash
            builder.Entity<QuizAttempt>()
                .HasIndex(a => new { a.ExamAssignmentId, a.StudentNumber })
                .IsUnique();

            // One attempt per student in a course exam; the attempts go with the deleted profile
            builder.Entity<QuizAttempt>()
                .HasIndex(a => new { a.ExamAssignmentId, a.UserId })
                .IsUnique();

            builder.Entity<QuizAttempt>()
                .HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            ConfigureCourses(builder);
        }

        // ---------- Courses ----------
        private static void ConfigureCourses(ModelBuilder builder)
        {
            builder.Entity<Course>(course =>
            {
                // Deleting a teacher keeps their courses (an administrator can hand them over)
                course.HasOne(c => c.Owner)
                    .WithMany()
                    .HasForeignKey(c => c.OwnerId)
                    .OnDelete(DeleteBehavior.SetNull);

                // A license in use cannot be deleted
                course.HasOne(c => c.License)
                    .WithMany()
                    .HasForeignKey(c => c.LicenseId)
                    .OnDelete(DeleteBehavior.Restrict);

                // The course it was copied from, and that course's author, may be deleted: the copy stays
                course.HasOne(c => c.BasedOnCourse)
                    .WithMany()
                    .HasForeignKey(c => c.BasedOnCourseId)
                    .OnDelete(DeleteBehavior.SetNull);
                course.HasOne(c => c.BasedOnOwner)
                    .WithMany()
                    .HasForeignKey(c => c.BasedOnOwnerId)
                    .OnDelete(DeleteBehavior.SetNull);

                // Subjects and grades, as for bank sections; deleting either side removes only the link
                course.HasMany(c => c.Categories)
                    .WithMany()
                    .UsingEntity("CourseCategories");
                course.HasMany(c => c.GradeLevels)
                    .WithMany()
                    .UsingEntity("CourseGradeLevels");

                // One course per code; NULL (joining with a code turned off) may repeat
                course.HasIndex(c => c.EnrollCode).IsUnique();
                course.HasIndex(c => c.OwnerId);
                course.HasIndex(c => c.Access);

                course.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_Courses_Access", "\"Access\" BETWEEN 0 AND 2");
                    // Open and public courses share their content, so its license must be known
                    t.HasCheckConstraint("CK_Courses_License", "\"Access\" = 0 OR \"LicenseId\" IS NOT NULL");
                });
            });

            // Leaving the course or deleting the profile removes the membership; a user is in a course once.
            // Only a student can wait for approval
            builder.Entity<CourseMember>(member =>
            {
                member.HasOne(m => m.Course)
                    .WithMany(c => c.Members)
                    .HasForeignKey(m => m.CourseId)
                    .OnDelete(DeleteBehavior.Cascade);
                member.HasOne(m => m.User)
                    .WithMany()
                    .HasForeignKey(m => m.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
                member.HasIndex(m => new { m.CourseId, m.UserId }).IsUnique();
                // Deleting a group leaves its students in the course
                member.HasOne(m => m.Group)
                    .WithMany(g => g.Members)
                    .HasForeignKey(m => m.GroupId)
                    .OnDelete(DeleteBehavior.SetNull);
                member.HasIndex(m => m.UserId);
                member.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_CourseMembers_GroupStudent", "\"GroupId\" IS NULL OR \"Role\" = 1");
                    t.HasCheckConstraint("CK_CourseMembers_Role", "\"Role\" BETWEEN 0 AND 1");
                    t.HasCheckConstraint("CK_CourseMembers_Status", "\"Status\" BETWEEN 0 AND 1");
                    t.HasCheckConstraint("CK_CourseMembers_PendingStudent", "\"Status\" = 0 OR \"Role\" = 1");
                });
            });

            builder.Entity<CourseGroup>(group =>
            {
                group.HasOne(g => g.Course)
                    .WithMany(c => c.Groups)
                    .HasForeignKey(g => g.CourseId)
                    .OnDelete(DeleteBehavior.Cascade);
                group.HasIndex(g => new { g.CourseId, g.Name }).IsUnique();
            });

            // A course owns its topics, a topic owns its items
            builder.Entity<CourseTopic>(topic =>
            {
                topic.HasOne(t => t.Course)
                    .WithMany(c => c.Topics)
                    .HasForeignKey(t => t.CourseId)
                    .OnDelete(DeleteBehavior.Cascade);
                // Without its last group a topic would be for everybody, so a group in use cannot be deleted. NoAction
                // is checked after the whole statement: deleting the course still removes both
                topic.HasMany(t => t.Groups)
                    .WithMany()
                    .UsingEntity("CourseTopicGroups",
                        link => link.HasOne(typeof(CourseGroup)).WithMany().HasForeignKey("GroupId").OnDelete(DeleteBehavior.NoAction),
                        link => link.HasOne(typeof(CourseTopic)).WithMany().HasForeignKey("TopicId").OnDelete(DeleteBehavior.Cascade));
                topic.Navigation(t => t.Groups).AutoInclude();
                topic.HasIndex(t => new { t.CourseId, t.Order });
                topic.HasIndex(t => t.CourseId)
                    .IsUnique()
                    .HasFilter("\"IsAnnouncements\"")
                    .HasDatabaseName("IX_CourseTopics_CourseId_Announcements");
                topic.ToTable(t => t.HasCheckConstraint("CK_CourseTopics_Order", "\"Order\" >= 1"));
            });

            // The announcements go with the course and stay when their author's account is deleted
            builder.Entity<CourseAnnouncement>(announcement =>
            {
                announcement.HasOne(a => a.Course)
                    .WithMany(c => c.Announcements)
                    .HasForeignKey(a => a.CourseId)
                    .OnDelete(DeleteBehavior.Cascade);
                announcement.HasOne(a => a.Author)
                    .WithMany()
                    .HasForeignKey(a => a.AuthorId)
                    .OnDelete(DeleteBehavior.SetNull);
                announcement.HasIndex(a => new { a.CourseId, a.CreatedOn });
            });

            // Deleting the target removes the item; exactly one target per item, each at most once per topic
            builder.Entity<CourseItem>(item =>
            {
                item.HasOne(i => i.Topic)
                    .WithMany(t => t.Items)
                    .HasForeignKey(i => i.TopicId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasOne(i => i.Resource)
                    .WithMany()
                    .HasForeignKey(i => i.ResourceId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasOne(i => i.Quiz)
                    .WithMany()
                    .HasForeignKey(i => i.QuizId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasOne(i => i.ExamAssignment)
                    .WithMany()
                    .HasForeignKey(i => i.ExamAssignmentId)
                    .OnDelete(DeleteBehavior.Cascade);
                item.HasOne(i => i.Assignment)
                    .WithMany()
                    .HasForeignKey(i => i.AssignmentId)
                    .OnDelete(DeleteBehavior.Cascade);
                // As for topics
                item.HasMany(i => i.Groups)
                    .WithMany()
                    .UsingEntity("CourseItemGroups",
                        link => link.HasOne(typeof(CourseGroup)).WithMany().HasForeignKey("GroupId").OnDelete(DeleteBehavior.NoAction),
                        link => link.HasOne(typeof(CourseItem)).WithMany().HasForeignKey("ItemId").OnDelete(DeleteBehavior.Cascade));
                item.Navigation(i => i.Groups).AutoInclude();
                item.HasIndex(i => new { i.TopicId, i.Order });
                item.HasIndex(i => new { i.TopicId, i.ResourceId }).IsUnique();
                item.HasIndex(i => new { i.TopicId, i.QuizId }).IsUnique();
                item.HasIndex(i => new { i.TopicId, i.ExamAssignmentId }).IsUnique();
                item.HasIndex(i => new { i.TopicId, i.AssignmentId }).IsUnique();
                item.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_CourseItems_OneTarget",
                        "(CASE WHEN \"ResourceId\" IS NULL THEN 0 ELSE 1 END"
                        + " + CASE WHEN \"QuizId\" IS NULL THEN 0 ELSE 1 END"
                        + " + CASE WHEN \"ExamAssignmentId\" IS NULL THEN 0 ELSE 1 END"
                        + " + CASE WHEN \"AssignmentId\" IS NULL THEN 0 ELSE 1 END) = 1");
                    t.HasCheckConstraint("CK_CourseItems_Order", "\"Order\" >= 1");
                });
            });

            builder.Entity<CourseItemVisit>(visit =>
            {
                visit.HasKey(v => new { v.ItemId, v.UserId });
                visit.HasOne(v => v.Item).WithMany().HasForeignKey(v => v.ItemId).OnDelete(DeleteBehavior.Cascade);
                visit.HasOne(v => v.User).WithMany().HasForeignKey(v => v.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            // An assignment belongs to its course and comes with its grade scale (like an exam)
            builder.Entity<Assignment>(assignment =>
            {
                assignment.HasOne(a => a.Course)
                    .WithMany()
                    .HasForeignKey(a => a.CourseId)
                    .OnDelete(DeleteBehavior.Cascade);
                assignment.HasOne(a => a.GradeScale)
                    .WithMany()
                    .HasForeignKey(a => a.GradeScaleId)
                    .OnDelete(DeleteBehavior.Restrict);
                assignment.Navigation(a => a.GradeScale).AutoInclude();
                assignment.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_Assignments_Accepts", "\"AcceptsText\" OR \"AcceptsFiles\"");
                    t.HasCheckConstraint("CK_Assignments_MaxPoints", $"\"MaxPoints\" BETWEEN 1 AND {Assignment.MaxPointsLimit}");
                    t.HasCheckConstraint("CK_Assignments_GradingMethod", "\"GradingMethod\" BETWEEN 0 AND 2");
                });
            });

            builder.Entity<AssignmentFile>(file =>
            {
                file.HasOne(f => f.Assignment)
                    .WithMany(a => a.Files)
                    .HasForeignKey(f => f.AssignmentId)
                    .OnDelete(DeleteBehavior.Cascade);
                file.HasIndex(f => f.StorageKey).IsUnique();
                file.ToTable(t => t.HasCheckConstraint("CK_AssignmentFiles_Size",
                    $"\"SizeBytes\" BETWEEN 1 AND {AssignmentFile.MaxSizeBytes}"));
            });

            // Students' work: an assignment (and so its course) with work in it is not deleted by accident.
            // One row per try, at most one draft; only handed-in work has a time and only graded work has points
            builder.Entity<AssignmentSubmission>(submission =>
            {
                submission.HasOne(s => s.Assignment)
                    .WithMany(a => a.Submissions)
                    .HasForeignKey(s => s.AssignmentId)
                    .OnDelete(DeleteBehavior.Restrict);
                submission.HasOne(s => s.User)
                    .WithMany()
                    .HasForeignKey(s => s.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
                submission.HasOne(s => s.ReviewedBy)
                    .WithMany()
                    .HasForeignKey(s => s.ReviewedById)
                    .OnDelete(DeleteBehavior.SetNull);
                // Work graded or handed in meanwhile is not overwritten or removed by a request that saw it before
                submission.Property(s => s.Status).IsConcurrencyToken();
                submission.Property(s => s.Points).HasPrecision(7, 2);
                submission.HasIndex(s => new { s.AssignmentId, s.UserId, s.Number }).IsUnique();
                submission.HasIndex(s => new { s.AssignmentId, s.UserId })
                    .IsUnique()
                    .HasFilter("\"Status\" = 0")
                    .HasDatabaseName("IX_AssignmentSubmissions_Draft");
                submission.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_AssignmentSubmissions_Number", "\"Number\" >= 1");
                    t.HasCheckConstraint("CK_AssignmentSubmissions_Status", "\"Status\" BETWEEN 0 AND 3");
                    t.HasCheckConstraint("CK_AssignmentSubmissions_SubmittedOn", "(\"Status\" = 0) = (\"SubmittedOn\" IS NULL)");
                    t.HasCheckConstraint("CK_AssignmentSubmissions_Points", "(\"Status\" = 3) = (\"Points\" IS NOT NULL)");
                    t.HasCheckConstraint("CK_AssignmentSubmissions_PointsRange", "\"Points\" >= 0");
                    t.HasCheckConstraint("CK_AssignmentSubmissions_Late", "\"LateBySeconds\" > 0");
                });
            });

            builder.Entity<SubmissionFile>(file =>
            {
                file.HasOne(f => f.Submission)
                    .WithMany(s => s.Files)
                    .HasForeignKey(f => f.SubmissionId)
                    .OnDelete(DeleteBehavior.Cascade);
                file.HasIndex(f => f.StorageKey).IsUnique();
                file.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_SubmissionFiles_Order", $"\"Order\" BETWEEN 1 AND {SubmissionFile.MaxPerSubmission}");
                    t.HasCheckConstraint("CK_SubmissionFiles_Size", $"\"SizeBytes\" BETWEEN 1 AND {SubmissionFile.MaxSizeBytes}");
                    t.HasCheckConstraint("CK_SubmissionFiles_ContentType",
                        "\"ContentType\" IN ('application/pdf', 'image/png', 'image/jpeg', 'image/webp')");
                });
            });

            // A course's own resources and quizzes: the service deletes them (and their files) before the
            // course, so the database refuses to orphan them by accident
            builder.Entity<Resource>()
                .HasOne(r => r.Course)
                .WithMany()
                .HasForeignKey(r => r.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.Entity<Quiz>()
                .HasOne(q => q.Course)
                .WithMany()
                .HasForeignKey(q => q.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
        }

        public DbSet<Resource> Resources { get; set; }
        public DbSet<ResourceFile> ResourceFiles { get; set; }
        public DbSet<ResourceVideo> ResourceVideos { get; set; }
        public DbSet<Category> Categories { get; set; }
        public DbSet<GradeLevel> GradeLevels { get; set; }
        public DbSet<License> Licenses { get; set; }
        public DbSet<OnlineLibrary> OnlineLibraries { get; set; }
        public DbSet<Favorite> Favorites { get; set; }
        public DbSet<Comment> Comments { get; set; }
        public DbSet<ReadingPosition> ReadingPositions { get; set; }
        public DbSet<Bookmark> Bookmarks { get; set; }
        public DbSet<Highlight> Highlights { get; set; }
        public DbSet<Report> Reports { get; set; }
        public DbSet<Section> Sections { get; set; }
        public DbSet<Quiz> Quizzes { get; set; }
        public DbSet<SchoolClass> SchoolClasses { get; set; }
        public DbSet<ExamAssignment> ExamAssignments { get; set; }
        public DbSet<QuizItem> QuizItems { get; set; }
        public DbSet<LessonItem> LessonItems { get; set; }
        public DbSet<Question> Questions { get; set; }
        public DbSet<AnswerOption> AnswerOptions { get; set; }
        public DbSet<CodeTestCase> CodeTestCases { get; set; }
        public DbSet<QuestionImage> QuestionImages { get; set; }
        public DbSet<DocumentImage> DocumentImages { get; set; }
        public DbSet<CodeCheck> CodeChecks { get; set; }
        public DbSet<QuizAttempt> QuizAttempts { get; set; }
        public DbSet<AttemptQuestion> AttemptQuestions { get; set; }
        public DbSet<PracticeSession> PracticeSessions { get; set; }
        public DbSet<PracticeAnswer> PracticeAnswers { get; set; }
        public DbSet<AttemptAnswer> AttemptAnswers { get; set; }
        public DbSet<GradeScale> GradeScales { get; set; }
        public DbSet<AttemptAnswerChoice> AttemptAnswerChoices { get; set; }
        public DbSet<Course> Courses { get; set; }
        public DbSet<CourseMember> CourseMembers { get; set; }
        public DbSet<CourseGroup> CourseGroups { get; set; }
        public DbSet<CourseTopic> CourseTopics { get; set; }
        public DbSet<CourseItem> CourseItems { get; set; }
        public DbSet<CourseItemVisit> CourseItemVisits { get; set; }
        public DbSet<CourseAnnouncement> CourseAnnouncements { get; set; }
        public DbSet<Assignment> Assignments { get; set; }
        public DbSet<AssignmentFile> AssignmentFiles { get; set; }
        public DbSet<AssignmentSubmission> AssignmentSubmissions { get; set; }
        public DbSet<SubmissionFile> SubmissionFiles { get; set; }
    }
}
