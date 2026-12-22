using System.Collections.Concurrent;
using System.Threading.Channels;

namespace SchoolLibrary.MdPreview;

/// <summary>
/// A document open in the preview. Its folder is watched: saving the file (editors often write a new
/// file and rename it over the old one) or changing a picture next to it tells the open pages to refresh.
/// </summary>
public sealed class PreviewDocument : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(150);

    private readonly FileSystemWatcher _watcher;
    private readonly Timer _timer;
    private readonly ConcurrentDictionary<Channel<bool>, byte> _subscribers = new();

    public PreviewDocument(int id, string fullPath)
    {
        Id = id;
        FullPath = fullPath;
        Folder = Path.GetDirectoryName(fullPath)!;
        FileName = Path.GetFileName(fullPath);

        _timer = new Timer(_ => Notify());
        _watcher = new FileSystemWatcher(Folder)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            // Only the folder itself: watching every subfolder of a large folder (a home folder) can run out
            // of inotify watches. A picture in a subfolder still shows at the next save.
            IncludeSubdirectories = false,
        };
        _watcher.Changed += OnChanged;
        _watcher.Created += OnChanged;
        _watcher.Deleted += OnChanged;
        _watcher.Renamed += OnChanged;
        _watcher.EnableRaisingEvents = true;
    }

    public int Id { get; }
    public string FullPath { get; }
    public string Folder { get; }
    public string FileName { get; }

    public int SubscriberCount => _subscribers.Count;

    /// <summary>The longest unsaved text an editor may send (five times the site's limit).</summary>
    public const int MaxDraftLength = 1_000_000;

    private readonly Lock _draftLock = new();
    private string? _draft;
    private DateTime _draftTime;

    /// <summary>
    /// The text in the editor that is not saved yet, shown instead of the file. Saving the file replaces it:
    /// a save that is newer than the draft clears it.
    /// </summary>
    public string? Draft
    {
        get
        {
            lock (_draftLock)
            {
                return _draft;
            }
        }
    }

    /// <summary>Sets (or, with null, drops) the unsaved text and refreshes the open pages at once.</summary>
    public void SetDraft(string? text, DateTime? now = null)
    {
        lock (_draftLock)
        {
            _draft = text;
            _draftTime = now ?? DateTime.UtcNow;
        }

        Notify();
    }

    /// <summary>Drops the draft when the file was written after it (the editor saved what it had).</summary>
    public void FileSaved(DateTime writtenUtc)
    {
        lock (_draftLock)
        {
            if (_draft != null && writtenUtc >= _draftTime)
            {
                _draft = null;
            }
        }
    }

    /// <summary>A channel that receives a value after each change, until it is unsubscribed.</summary>
    public Channel<bool> Subscribe()
    {
        var channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        _subscribers.TryAdd(channel, 0);
        return channel;
    }

    public void Unsubscribe(Channel<bool> channel) => _subscribers.TryRemove(channel, out _);

    /// <summary>True when a change of <paramref name="path"/> should refresh this document.</summary>
    public bool IsRelevant(string path) =>
        string.Equals(path, FullPath, StringComparison.Ordinal) || LocalFiles.ImageType(path) != null;

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (IsRelevant(e.FullPath) || (e is RenamedEventArgs renamed && IsRelevant(renamed.OldFullPath)))
        {
            if (string.Equals(e.FullPath, FullPath, StringComparison.Ordinal) && File.Exists(FullPath))
            {
                FileSaved(File.GetLastWriteTimeUtc(FullPath));
            }

            _timer.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void Notify()
    {
        foreach (var channel in _subscribers.Keys)
        {
            channel.Writer.TryWrite(true);
        }
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _timer.Dispose();
    }
}

/// <summary>The documents opened in this preview server, each with a small number in its address.</summary>
public sealed class DocumentRegistry : IDisposable
{
    public const int MaxDocuments = 100;

    private readonly ConcurrentDictionary<int, PreviewDocument> _byId = new();
    private readonly ConcurrentDictionary<string, PreviewDocument> _byPath = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private int _nextId;

    public IReadOnlyCollection<PreviewDocument> All => _byId.Values.OrderBy(d => d.Id).ToList();

    public PreviewDocument? Find(int id) => _byId.GetValueOrDefault(id);

    /// <summary>Opens a Markdown file (or returns it, when it is already open); null with a reason otherwise.</summary>
    public PreviewDocument? Open(string path, out string? error)
    {
        error = null;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Невалиден път.";
            return null;
        }

        if (!LocalFiles.IsMarkdown(full))
        {
            error = "Прегледът показва само Markdown файлове (.md, .markdown).";
            return null;
        }

        if (!File.Exists(full))
        {
            error = "Файлът не съществува.";
            return null;
        }

        lock (_lock)
        {
            if (_byPath.TryGetValue(full, out var existing))
            {
                return existing;
            }

            if (_byId.Count >= MaxDocuments)
            {
                error = $"Отворени са {MaxDocuments} документа — рестартирайте прегледа.";
                return null;
            }

            var document = new PreviewDocument(++_nextId, full);
            _byId[document.Id] = document;
            _byPath[full] = document;
            return document;
        }
    }

    public int SubscriberCount => _byId.Values.Sum(d => d.SubscriberCount);

    public void Dispose()
    {
        foreach (var document in _byId.Values)
        {
            document.Dispose();
        }
    }
}
