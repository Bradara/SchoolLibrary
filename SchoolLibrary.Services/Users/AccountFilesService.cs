using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SchoolLibrary.Data;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Users;

public class AccountFilesService : IAccountFilesService
{
    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;
    private readonly ILogger<AccountFilesService> _logger;

    public AccountFilesService(ApplicationDbContext context, IFileStorage storage, ILogger<AccountFilesService> logger)
    {
        _context = context;
        _storage = storage;
        _logger = logger;
    }

    public async Task<IReadOnlyList<string>> GetKeysAsync(string userId) =>
        await _context.SubmissionFiles
            .Where(f => f.Submission.UserId == userId)
            .Select(f => f.StorageKey)
            .ToListAsync();

    public async Task DeleteAsync(IReadOnlyList<string> keys)
    {
        foreach (var key in keys)
        {
            try
            {
                await _storage.DeleteAsync(key);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "The file {Key} of a deleted account was not removed from the storage.", key);
            }
        }
    }
}
