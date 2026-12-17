using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>Shows what a quiz is made of and what the question bank can add to it (reading only).</summary>
public interface IQuizCompositionService
{
    /// <summary>The quiz's lines with their subject and topic, and the totals per topic.</summary>
    Task<QuizComposition> GetCompositionAsync(int quizId);

    /// <summary>
    /// The topics and questions of the quiz owner's bank that match the filter. The caller checks that the
    /// user may manage the quiz.
    /// </summary>
    Task<BankOffer> GetOfferAsync(Quiz quiz, BankFilter filter, int page = 1, int pageSize = 20);
}
