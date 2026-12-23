using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Services.Exams;

/// <summary>Checks how the points of an exam or an assignment become a grade: the method and the picked scale.</summary>
internal static class GradingChoice
{
    /// <summary>
    /// A known method, and a scale (when one is picked) of <paramref name="scaleOwnerId"/>, so the grades stay that
    /// teacher's. Returns the error to show, or null.
    /// </summary>
    public static async Task<string?> ValidateAsync(
        ApplicationDbContext context, GradingMethod method, int? scaleId, string? scaleOwnerId)
    {
        if (!Enum.IsDefined(method))
        {
            return "Изберете начин на оценяване.";
        }

        if (method != GradingMethod.Thresholds || scaleId == null)
        {
            return null;
        }

        var scale = await context.GradeScales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scaleId);
        return scale != null && scale.OwnerId == scaleOwnerId ? null : "Изберете една от скалите на учителя.";
    }

    /// <summary>A formula uses no scale.</summary>
    public static int? ScaleToStore(GradingMethod method, int? scaleId) =>
        method == GradingMethod.Thresholds ? scaleId : null;
}
