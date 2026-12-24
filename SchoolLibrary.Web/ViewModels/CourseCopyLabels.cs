using SchoolLibrary.Services.Courses;

namespace SchoolLibrary.ViewModels
{
    /// <summary>The words about a copied course that the page and the message after copying share.</summary>
    public static class CourseCopyLabels
    {
        /// <summary>"1 материал", "5 материала".</summary>
        public static string Count(int count, string one, string many) => count == 1 ? "1 " + one : $"{count} {many}";

        /// <summary>How many things of the course will not be in the copy, whatever the reason.</summary>
        public static int LeftOut(CourseCopy copy) =>
            copy.MissingFiles.Count + copy.NotAllowed.Count + copy.Unavailable + copy.ClassExams;

        /// <summary>
        /// The message on the page of the new course. Only counts: it travels in a cookie, and the names were on the
        /// page the teacher confirmed.
        /// </summary>
        public static string Done(CourseCopy copy)
        {
            var message = "Курсът е копиран. Новият курс е частен — ученици се добавят от „Участници“, а името се сменя от „Настройки“.";
            if (copy.BankSection != null)
            {
                message += $" Копираните въпроси са в банката ви, в раздел {copy.BankSection}.";
            }

            var leftOut = LeftOut(copy);
            return leftOut == 0 ? message : message + $" Не са копирани: {Count(leftOut, "елемент", "елемента")}.";
        }
    }
}
