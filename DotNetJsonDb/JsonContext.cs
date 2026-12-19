using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;

namespace DotNetJsonDb;

/// <summary>Stores objects of type <typeparamref name="T"/> in a JSON file.</summary>
public class JsonContext<T> where T : class
{
    private static readonly ConcurrentDictionary<string, object> FileLocks = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly string _filePath;
    private readonly object _fileLock;
    private readonly PropertyInfo _idProperty;
    private readonly Dictionary<int, TrackedEntry> _trackedItems = new();

    public JsonContext(string basePath = "Database")
    {
        if (string.IsNullOrWhiteSpace(basePath))
            throw new ArgumentException("A base path is required.", nameof(basePath));

        var fullBasePath = Path.GetFullPath(basePath);
        Directory.CreateDirectory(fullBasePath);
        _filePath = Path.Combine(fullBasePath, typeof(T).Name + ".json");
        _fileLock = FileLocks.GetOrAdd(_filePath, _ => new object());

        _idProperty = typeof(T).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(p => p.Name.Equals("Id", StringComparison.OrdinalIgnoreCase) &&
                                 p.PropertyType == typeof(int) &&
                                 p.GetMethod is { IsPublic: true } &&
                                 p.SetMethod is { IsPublic: true })
            ?? throw new InvalidOperationException("Type T must have a public read-write integer property named 'Id'.");
    }

    /// <summary>Marks an item for insertion. Assigns the next ID when <c>Id</c> is zero. Persist with <see cref="SaveChanges"/>.</summary>
    public void Add(T item)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_fileLock)
        {
            var items = ReadItems();
            var id = GetId(item);
            if (id == 0)
            {
                var maxStoredId = items.Select(GetId).DefaultIfEmpty(0).Max();
                var maxPendingId = _trackedItems.Values
                    .Where(entry => entry.IsAdded)
                    .Select(entry => entry.Id)
                    .DefaultIfEmpty(0)
                    .Max();
                id = checked(Math.Max(maxStoredId, maxPendingId) + 1);
                _idProperty.SetValue(item, id);
            }

            if (items.Any(existing => GetId(existing) == id) || _trackedItems.ContainsKey(id))
                throw new InvalidOperationException($"An item with ID {id} already exists.");

            _trackedItems.Add(id, new TrackedEntry(id, item, Serialize(item)) { IsAdded = true });
        }
    }

    /// <summary>Returns the first item matching the predicate, or null if no item matches.</summary>
    public T? Get(Expression<Func<T, bool>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var matches = predicate.Compile();

        lock (_fileLock)
        {
            var item = ReadItems().FirstOrDefault(matches);
            return item is null ? null : Track(item);
        }
    }

    /// <summary>Returns whether any item matches the predicate.</summary>
    public bool Any(Expression<Func<T, bool>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var matches = predicate.Compile();

        lock (_fileLock)
            return ReadItems().Any(matches);
    }

    /// <summary>Projects matching items to a list of selected values.</summary>
    public List<TResult> Select<TResult>(
        Expression<Func<T, bool>> predicate,
        Expression<Func<T, TResult>> selector)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(selector);
        var matches = predicate.Compile();
        var project = selector.Compile();

        lock (_fileLock)
            return ReadItems().Where(matches).Select(project).ToList();
    }

    /// <summary>Returns all items. Returns an empty list if the data file does not exist.</summary>
    public List<T> GetAll()
    {
        lock (_fileLock)
            return ReadItems().Select(Track).Where(item => item is not null).Cast<T>().ToList();
    }

    /// <summary>Returns all items matching the predicate.</summary>
    public List<T> GetAll(Expression<Func<T, bool>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var matches = predicate.Compile();

        lock (_fileLock)
            return ReadItems().Where(matches).Select(Track).Where(item => item is not null).Cast<T>().ToList();
    }

    /// <summary>Saves tracked additions, updates, and deletions and returns the number of affected items.</summary>
    public int SaveChanges()
    {
        lock (_fileLock)
        {
            var changedEntries = _trackedItems.Values
                .Where(entry => entry.IsAdded || entry.IsDeleted ||
                    !string.Equals(entry.OriginalJson, Serialize(entry.Entity), StringComparison.Ordinal))
                .ToList();
            if (changedEntries.Count == 0)
                return 0;

            foreach (var entry in changedEntries)
            {
                if (entry.IsDeleted && !entry.IsAdded)
                    continue;
                if (GetId(entry.Entity) != entry.Id)
                    throw new InvalidOperationException("Changing an item's Id after it has been added or loaded is not supported.");
            }

            var items = ReadItems();
            foreach (var entry in changedEntries)
            {
                if (entry.IsAdded)
                {
                    if (items.Any(item => GetId(item) == entry.Id))
                        throw new InvalidOperationException($"An item with ID {entry.Id} already exists.");
                    items.Add(entry.Entity);
                    continue;
                }

                var index = items.FindIndex(item => GetId(item) == entry.Id);
                if (index < 0)
                    throw new KeyNotFoundException($"No item with ID {entry.Id} exists in the data file.");
                if (entry.IsDeleted)
                    items.RemoveAt(index);
                else
                    items[index] = entry.Entity;
            }

            WriteItems(items);
            foreach (var entry in changedEntries)
            {
                if (entry.IsDeleted)
                    _trackedItems.Remove(entry.Id);
                else
                {
                    entry.IsAdded = false;
                    entry.OriginalJson = Serialize(entry.Entity);
                }
            }

            return changedEntries.Count;
        }
    }

    /// <summary>Marks an item for deletion. The deletion is persisted by <see cref="SaveChanges"/>.</summary>
    public void Remove(T item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var id = GetId(item);

        lock (_fileLock)
        {
            if (_trackedItems.TryGetValue(id, out var tracked))
            {
                if (tracked.IsAdded)
                    _trackedItems.Remove(id);
                else
                    tracked.IsDeleted = true;
            }
            else
                _trackedItems.Add(id, new TrackedEntry(id, item, Serialize(item)) { IsDeleted = true });
        }
    }

    private T? Track(T item)
    {
        var id = GetId(item);
        if (_trackedItems.TryGetValue(id, out var existing))
            return existing.IsDeleted ? null : existing.Entity;

        _trackedItems.Add(id, new TrackedEntry(id, item, Serialize(item)));
        return item;
    }

    private static string Serialize(T item) => JsonSerializer.Serialize(item);

    private List<T> ReadItems()
    {
        if (!File.Exists(_filePath))
            return new List<T>();

        var json = File.ReadAllText(_filePath);
        var items = JsonSerializer.Deserialize<List<T>>(json)
            ?? throw new JsonException($"The data file '{_filePath}' contains JSON null instead of an array.");
        if (items.Any(item => item is null))
            throw new JsonException($"The data file '{_filePath}' contains a null item.");

        return items;
    }

    private void WriteItems(List<T> items)
    {
        var tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(items));
            File.Move(tempPath, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private int GetId(T item) => (int)(_idProperty.GetValue(item)
        ?? throw new InvalidOperationException("An item's Id property cannot be null."));

    private sealed class TrackedEntry
    {
        public TrackedEntry(int id, T entity, string originalJson)
        {
            Id = id;
            Entity = entity;
            OriginalJson = originalJson;
        }

        public int Id { get; }
        public T Entity { get; }
        public string OriginalJson { get; set; }
        public bool IsAdded { get; set; }
        public bool IsDeleted { get; set; }
    }
}
