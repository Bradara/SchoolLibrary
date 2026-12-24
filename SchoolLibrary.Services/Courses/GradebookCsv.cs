using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// The gradebook as a CSV file that opens in Excel with Bulgarian settings: semicolons between the cells, a comma
/// in the numbers, and a byte order mark so that the Cyrillic text is read as UTF-8.
/// </summary>
public static class GradebookCsv
{
    public const string ContentType = "text/csv; charset=utf-8";

    // Together with the date the name stays under the 255 bytes a file system allows for Cyrillic text
    private const int MaxTitleLength = 60;
    private const int MaxGroupLength = 30;

    private static readonly CsvConfiguration Format = new(CultureInfo.InvariantCulture)
    {
        Delimiter = ";",
        NewLine = "\r\n",
        // Students write their own names: a cell that starts like a formula must stay a text in the spreadsheet
        InjectionOptions = InjectionOptions.Escape
    };

    /// <summary>The download name: "Дневник - Информатика 8 клас - 2026-12-24.csv".</summary>
    public static string FileNameFor(CourseGradebook book, GradebookColumnKind? show, DateTime date)
    {
        var what = show switch
        {
            GradebookColumnKind.Exam => "Изпити",
            GradebookColumnKind.Assignment => "Задания",
            _ => "Дневник"
        };
        var title = FileNames.Clean(book.Course.Title, MaxTitleLength);
        var group = book.ShownGroup == null ? null : " - " + FileNames.Clean(book.ShownGroup, MaxGroupLength);
        return $"{what} - {(title.Length == 0 ? "курс" : title)}{group} - {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.csv";
    }

    /// <summary>One line for each student. A column with marks takes two: the mark (or the state) and the points.</summary>
    public static byte[] Build(CourseGradebook book)
    {
        var maxima = Enumerable.Range(0, book.Columns.Count).Select(i => CommonMaximum(book, i)).ToList();
        var notes = book.Rows.Select(row => Note(book, row)).ToList();
        var hasNotes = notes.Any(n => n.Length > 0);

        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using (var csv = new CsvWriter(text, Format))
        {
            csv.WriteField("Ученик");
            WriteGroup("Група");
            for (var i = 0; i < book.Columns.Count; i++)
            {
                var column = book.Columns[i];
                if (column.Grading != null)
                {
                    csv.WriteField($"{column.Title} — оценка");
                }

                csv.WriteField($"{column.Title} — точки{(maxima[i] is { } max ? $" (от {QuizPoints.Format(max)})" : null)}");
            }

            csv.WriteField("Средна");
            WriteNote("Бележка");
            csv.NextRecord();

            for (var r = 0; r < book.Rows.Count; r++)
            {
                var row = book.Rows[r];
                csv.WriteField(row.StudentName);
                WriteGroup(row.Group?.Name);
                for (var i = 0; i < book.Columns.Count; i++)
                {
                    WriteCell(csv, book.Columns[i], row.Cells[i], maxima[i]);
                }

                csv.WriteField(row.Average is { } average ? GradebookText.Average(average) : null);
                WriteNote(notes[r]);
                csv.NextRecord();
            }

            void WriteGroup(string? group)
            {
                if (book.Groups is { Count: > 0 })
                {
                    csv.WriteField(group);
                }
            }

            void WriteNote(string note)
            {
                if (hasNotes)
                {
                    csv.WriteField(note);
                }
            }
        }

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return [.. utf8.GetPreamble(), .. utf8.GetBytes(text.ToString())];
    }

    private static void WriteCell(CsvWriter csv, GradebookColumn column, GradebookCell cell, decimal? commonMaximum)
    {
        var state = GradebookText.State(cell.State);
        if (column.Grading is { } grading)
        {
            csv.WriteField(cell.Mark is { } mark ? grading.Format(mark) : state);
            state = null;
        }

        csv.WriteField(cell.Points is { } points ? Points(points, cell.MaxPoints, commonMaximum) : state);
    }

    // Exams with drawn questions can have different maxima. "5 от 20", as Excel reads "5/20" as a date
    private static string Points(decimal points, decimal? maximum, decimal? commonMaximum) =>
        commonMaximum != null || maximum == null
            ? QuizPoints.Format(points)
            : $"{QuizPoints.Format(points)} от {QuizPoints.Format(maximum.Value)}";

    /// <summary>The maximum of the column when it is the same for everybody with points; otherwise null.</summary>
    private static decimal? CommonMaximum(CourseGradebook book, int column)
    {
        var maxima = book.Rows.Select(r => r.Cells[column]).Where(c => c.Points != null).Select(c => c.MaxPoints).Distinct().ToList();
        return maxima.Count == 1 ? maxima[0] : null;
    }

    private static string Note(CourseGradebook book, GradebookRow row)
    {
        var late = book.Columns.Where((_, i) => row.Cells[i].IsLate).Select(c => c.Title).ToList();
        return string.Join("; ", new[]
        {
            row.IsMember ? null : "вече не е в курса",
            late.Count == 0 ? null : "закъсняло: " + string.Join(", ", late)
        }.Where(n => n != null));
    }
}
