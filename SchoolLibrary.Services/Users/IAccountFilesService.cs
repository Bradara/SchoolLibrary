namespace SchoolLibrary.Services.Users;

/// <summary>
/// The stored files that go away with an account: those of the student's work on assignments. The database removes
/// their rows with the account but knows nothing of the storage, so whoever deletes an account asks for the keys
/// first, deletes the account, and then deletes the files.
/// </summary>
public interface IAccountFilesService
{
    Task<IReadOnlyList<string>> GetKeysAsync(string userId);

    /// <summary>
    /// Deletes the files. The account is already gone, so a file the storage could not delete is logged and the
    /// others go on.
    /// </summary>
    Task DeleteAsync(IReadOnlyList<string> keys);
}
