using System.Globalization;

namespace SchoolLibrary.Services.Courses;

/// <summary>Texts of the gradebook shared by the page and the exported file.</summary>
public static class GradebookText
{
    /// <summary>An average mark, always with two decimals and a comma: "4,50".</summary>
    public static string Average(decimal average) =>
        average.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>The state of a cell without points; null when there is nothing to say.</summary>
    public static string? State(GradebookState state) => state switch
    {
        GradebookState.InProgress => "решава",
        GradebookState.Waiting => "за проверка",
        GradebookState.Checking => "програмите се проверяват",
        GradebookState.Returned => "върнато",
        GradebookState.Missing => "липсва",
        GradebookState.NotForStudent => "—",
        _ => null
    };
}
