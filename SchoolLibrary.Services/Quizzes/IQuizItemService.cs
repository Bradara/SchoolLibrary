using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>Composes a quiz from the question bank: pinned questions and random-from-section draws.</summary>
public interface IQuizItemService
{
    /// <summary>The quiz's items, ordered, with their question and section loaded (for the authoring page).</summary>
    Task<IReadOnlyList<QuizItem>> GetItemsAsync(int quizId);

    /// <summary>Pins a specific bank question to the quiz. Fails when the quiz/question is missing or not allowed.</summary>
    Task<ServiceResult<QuizItem>> AddFixedQuestionAsync(int quizId, int questionId, string userId, bool isAdministrator);

    /// <summary>
    /// Pins several bank questions at once, in the given order, and returns how many were added; those already
    /// in the quiz are skipped. Nothing is added when one of them is missing or from someone else's bank.
    /// </summary>
    Task<ServiceResult<int>> AddQuestionsAsync(int quizId, IReadOnlyCollection<int> questionIds, string userId, bool isAdministrator);

    /// <summary>
    /// Creates a new question in the owner's root bank section and pins it to the quiz, so a question
    /// typed on the quiz lives in the bank. Fails when the quiz is missing, not allowed, or input invalid.
    /// </summary>
    Task<ServiceResult<QuizItem>> AddNewQuestionAsync(int quizId, QuestionInput input, string userId, bool isAdministrator);

    /// <summary>Adds a "draw N random questions from a section" item. Fails when missing, not allowed, or the count is invalid.</summary>
    Task<ServiceResult<QuizItem>> AddRandomSectionAsync(int quizId, int sectionId, int pickCount, string userId, bool isAdministrator);

    /// <summary>Removes an item. Fails when it is missing or not allowed.</summary>
    Task<ServiceResult<QuizItem>> DeleteItemAsync(int itemId, string userId, bool isAdministrator);

    /// <summary>Moves an item one place up or down in the quiz. Fails when it is missing or not allowed.</summary>
    Task<ServiceResult<QuizItem>> MoveItemAsync(int itemId, bool up, string userId, bool isAdministrator);

    /// <summary>
    /// Resolves the quiz's items into a concrete ordered list of questions (with options): the pinned
    /// questions plus a random draw from each random item. Random items use <paramref name="rng"/>, as do
    /// the question and option shuffles when the quiz has them switched on. With a student's
    /// <paramref name="history"/> the draws prefer the questions that are hard for them or new to them.
    /// </summary>
    Task<IReadOnlyList<Question>> ResolveAsync(int quizId, Random? rng = null, QuestionHistory? history = null);
}
