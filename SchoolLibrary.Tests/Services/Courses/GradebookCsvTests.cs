using System.Globalization;
using System.Text;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services.Courses;

public class GradebookCsvTests
{
    private static GradebookColumn Column(string title, bool marks = true) => new(GradebookColumnKind.Exam, 1, title, null, false,
        marks ? ExamGrading.Formula(GradingMethod.TwoPlusFour) : null, null, true, null, 0);

    private static GradebookCell Graded(decimal points, decimal max, decimal? mark = null, bool late = false) =>
        new(GradebookState.Graded, 1, points, max, mark, late);

    private static GradebookRow Row(string name, params GradebookCell[] cells) =>
        new(name, name, true, cells, GradebookRow.AverageOf(cells));

    private static string[] Lines(GradebookColumn[] columns, params GradebookRow[] rows)
    {
        var text = new UTF8Encoding(false).GetString(GradebookCsv.Build(new CourseGradebook(new Course { Title = "Курс" }, columns, rows))[3..]);
        Assert.EndsWith("\r\n", text);
        return text[..^2].Split("\r\n");
    }

    [Fact]
    public void Build_StartsWithTheByteOrderMark_SoExcelReadsTheCyrillic()
    {
        var file = GradebookCsv.Build(new CourseGradebook(new Course(), [], []));

        Assert.Equal([0xEF, 0xBB, 0xBF], file[..3]);
        Assert.Equal("Ученик;Средна\r\n", Encoding.UTF8.GetString(file[3..]));
    }

    [Theory]
    [InlineData("bg-BG")]
    [InlineData("en-US")]
    public void Build_WritesMarksAndPoints_WithACommaInEveryCulture(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            Assert.Equal(
            [
                "Ученик;Изпит — оценка;Изпит — точки (от 10);Домашно — точки (от 5);Средна",
                "Ана;4,20;5,5;2,5;4,20"
            ], Lines([Column("Изпит"), Column("Домашно", marks: false)], Row("Ана", Graded(5.5m, 10, 4.2m), Graded(2.5m, 5))));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData(GradebookState.Missing, "липсва")]
    [InlineData(GradebookState.Waiting, "за проверка")]
    [InlineData(GradebookState.Returned, "върнато")]
    [InlineData(GradebookState.NotStarted, "")]
    public void Build_SaysTheStateOnce_WhenThereAreNoPoints(GradebookState state, string text)
    {
        var lines = Lines([Column("Изпит"), Column("Домашно", marks: false)], Row("Ана", new GradebookCell(state), new GradebookCell(state)));

        Assert.Equal($"Ана;{text};;{text};", lines[1]);
    }

    [Fact]
    public void Build_WritesTheMaximumInTheCell_WhenItDiffers()
    {
        var lines = Lines([Column("Изпит")], Row("Ана", Graded(5, 20, 3)), Row("Борис", Graded(7.5m, 10, 5)));

        Assert.Equal("Ученик;Изпит — оценка;Изпит — точки;Средна", lines[0]);
        Assert.Equal(["Ана;3,00;5 от 20;3,00", "Борис;5,00;7,5 от 10;5,00"], lines[1..]);
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+359")]
    [InlineData("-2")]
    [InlineData("@SUM(A1)")]
    [InlineData("=HYPERLINK(\"http://x\";\"y\")")]
    public void Build_KeepsATextThatLooksLikeAFormula_AsText(string name)
    {
        var lines = Lines([Column(name, marks: false)], Row(name, Graded(1, 2)));

        Assert.StartsWith("\"'" + name[0], lines[1]);
        Assert.StartsWith("Ученик;\"'" + name[0], lines[0]);
    }

    [Fact]
    public void Build_QuotesTheSeparator()
    {
        Assert.StartsWith("\"Ана; \"\"Ани\"\"\";", Lines([], Row("Ана; \"Ани\""))[1]);
    }

    [Fact]
    public void Build_AddsNotes_OnlyWhenThereAreAny()
    {
        var lines = Lines([Column("Изпит", marks: false), Column("Домашно", marks: false)],
            Row("Ана", Graded(1, 2, late: true), Graded(1, 2, late: true)) with { IsMember = false },
            Row("Борис", Graded(2, 2), Graded(2, 2)));

        Assert.EndsWith(";Средна;Бележка", lines[0]);
        Assert.Equal("Ана;1;1;;\"вече не е в курса; закъсняло: Изпит, Домашно\"", lines[1]);
        Assert.Equal("Борис;2;2;;", lines[2]);
    }

    [Theory]
    [InlineData("КМИТ: 5/6 клас", null, "Дневник - КМИТ 5 6 клас - 2026-12-04.csv")]
    [InlineData("Курс", GradebookColumnKind.Exam, "Изпити - Курс - 2026-12-04.csv")]
    [InlineData("???", GradebookColumnKind.Assignment, "Задания - курс - 2026-12-04.csv")]
    public void FileNameFor_IsMadeFromTheTitle(string title, GradebookColumnKind? show, string expected) =>
        Assert.Equal(expected, GradebookCsv.FileNameFor(new CourseGradebook(new Course { Title = title }, [], []), show, new DateTime(2026, 12, 4)));

    [Fact]
    public void FileNameFor_FitsAFileSystem()
    {
        var name = GradebookCsv.FileNameFor(new CourseGradebook(new Course { Title = new string('щ', 200) }, [], []), null, DateTime.Now);

        Assert.True(Encoding.UTF8.GetByteCount(name) <= 255);
    }
}
