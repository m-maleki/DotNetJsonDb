using System.Text.Json;
using DotNetJsonDb;
using Xunit;

namespace DotNetJsonDb.Tests;

public sealed class JsonContextTests
{
    [Fact]
    public void Add_QueuesItem_UntilSaveChanges()
    {
        using var store = new TestStore();
        var context = store.CreateContext();
        var item = new Product { Id = 1, Name = "Keyboard", Price = 49.99m };

        context.Add(item);

        Assert.False(File.Exists(store.FilePath));
        Assert.Equal(1, context.SaveChanges());
        Assert.True(File.Exists(store.FilePath));
        Assert.Equal("Keyboard", Assert.Single(context.GetAll()).Name);
        Assert.Equal(0, context.SaveChanges());
    }

    [Fact]
    public void Add_AssignsIncreasingIdsToNewItems()
    {
        using var store = new TestStore();
        var context = store.CreateContext();
        var first = new Product { Name = "First" };
        var second = new Product { Name = "Second" };

        context.Add(first);
        context.Add(second);

        Assert.Equal(1, first.Id);
        Assert.Equal(2, second.Id);
        Assert.Equal(2, context.SaveChanges());
        Assert.Equal(new[] { 1, 2 }, store.CreateContext().GetAll().Select(item => item.Id));
    }

    [Fact]
    public void Add_AssignsNextIdAfterStoredAndExplicitPendingIds()
    {
        using var store = new TestStore();
        store.WriteProducts(new Product { Id = 7, Name = "Existing" });
        var context = store.CreateContext();
        var explicitId = new Product { Id = 10, Name = "Explicit" };
        var automaticId = new Product { Name = "Automatic" };

        context.Add(explicitId);
        context.Add(automaticId);

        Assert.Equal(10, explicitId.Id);
        Assert.Equal(11, automaticId.Id);
        Assert.Equal(2, context.SaveChanges());
        Assert.Equal(new[] { 7, 10, 11 }, store.CreateContext().GetAll().Select(item => item.Id));
    }

    [Fact]
    public void Add_RejectsNullAndDuplicateIds()
    {
        using var store = new TestStore();
        var context = store.CreateContext();
        Product? nullItem = null;

        Assert.Throws<ArgumentNullException>(() => context.Add(nullItem!));

        context.Add(new Product { Id = 4, Name = "First" });
        Assert.Throws<InvalidOperationException>(() => context.Add(new Product { Id = 4, Name = "Duplicate" }));
    }

    [Fact]
    public void Add_DetectsDuplicateAlreadyInFile()
    {
        using var store = new TestStore();
        var context = store.CreateContext();
        File.WriteAllText(store.FilePath, "[{\"Id\":7,\"Name\":\"Existing\",\"Price\":1}]");

        Assert.Throws<InvalidOperationException>(() => context.Add(new Product { Id = 7, Name = "Duplicate" }));
    }

    [Fact]
    public void SaveChanges_DetectsDuplicateAddedOutsideContext_WithoutOverwritingFile()
    {
        using var store = new TestStore();
        var context = store.CreateContext();
        context.Add(new Product { Id = 8, Name = "Queued" });
        const string externalJson = "[{\"Id\":8,\"Name\":\"External\",\"Price\":2}]";
        File.WriteAllText(store.FilePath, externalJson);

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Equal(externalJson, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Get_ReturnsFirstMatch_AndTracksEntityForSaveChanges()
    {
        using var store = new TestStore();
        store.WriteProducts(
            new Product { Id = 1, Name = "Mouse", Price = 10 },
            new Product { Id = 2, Name = "Mouse", Price = 20 },
            new Product { Id = 3, Name = "Keyboard", Price = 50 });
        var context = store.CreateContext();

        var found = context.Get(item => item.Name == "Mouse");

        Assert.NotNull(found);
        Assert.Equal(1, found.Id);
        found.Price = 15;
        Assert.Equal(1, context.SaveChanges());
        Assert.Equal(15, store.CreateContext().Get(item => item.Id == 1)!.Price);
    }

    [Fact]
    public void Get_ReturnsNullWhenNoItemMatches()
    {
        using var store = new TestStore();
        store.WriteProducts(new Product { Id = 1, Name = "Mouse" });

        Assert.Null(store.CreateContext().Get(item => item.Name == "Missing"));
    }

    [Fact]
    public void Get_RejectsNullPredicate()
    {
        using var store = new TestStore();

        Assert.Throws<ArgumentNullException>(() => store.CreateContext().Get(null!));
    }

    [Fact]
    public void Any_ReturnsWhetherPredicateMatchesAnItem()
    {
        using var store = new TestStore();
        store.WriteProducts(
            new Product { Id = 1, Name = "Mouse", Price = 10 },
            new Product { Id = 2, Name = "Keyboard", Price = 50 });
        var context = store.CreateContext();

        Assert.True(context.Any(item => item.Name == "Mouse"));
        Assert.False(context.Any(item => item.Price < 5));
    }

    [Fact]
    public void Any_ReturnsFalseWhenFileIsMissing()
    {
        using var store = new TestStore();

        Assert.False(store.CreateContext().Any(item => item.Id == 1));
    }

    [Fact]
    public void Any_RejectsNullPredicate()
    {
        using var store = new TestStore();

        Assert.Throws<ArgumentNullException>(() => store.CreateContext().Any(null!));
    }

    [Fact]
    public void Select_ReturnsOnlyProjectedValuesForMatchingItems()
    {
        using var store = new TestStore();
        store.WriteProducts(
            new Product { Id = 1, Name = "Mouse", Price = 10 },
            new Product { Id = 2, Name = "Keyboard", Price = 50 },
            new Product { Id = 3, Name = "Mouse", Price = 20 });
        var context = store.CreateContext();

        var prices = context.Select(item => item.Name == "Mouse", item => item.Price);

        Assert.Equal(new[] { 10m, 20m }, prices);
    }

    [Fact]
    public void Select_ReturnsEmptyListWhenNoItemsMatch()
    {
        using var store = new TestStore();

        Assert.Empty(store.CreateContext().Select(item => item.Id == 1, item => item.Name));
    }

    [Fact]
    public void Select_RejectsNullPredicateOrSelector()
    {
        using var store = new TestStore();
        var context = store.CreateContext();

        Assert.Throws<ArgumentNullException>(() => context.Select<string>(null!, item => item.Name));
        Assert.Throws<ArgumentNullException>(() => context.Select<string>(item => true, null!));
    }

    [Fact]
    public void GetAll_ReturnsAllItems_AndUsesIdentityTracking()
    {
        using var store = new TestStore();
        store.WriteProducts(
            new Product { Id = 1, Name = "Mouse" },
            new Product { Id = 2, Name = "Keyboard" });
        var context = store.CreateContext();

        var all = context.GetAll();
        var firstByQuery = context.Get(item => item.Id == 1);

        Assert.Equal(2, all.Count);
        Assert.Same(all[0], firstByQuery);
    }

    [Fact]
    public void GetAllWithPredicate_ReturnsOnlyMatches_AndTracksThem()
    {
        using var store = new TestStore();
        store.WriteProducts(
            new Product { Id = 1, Name = "Mouse", Price = 10 },
            new Product { Id = 2, Name = "Keyboard", Price = 50 },
            new Product { Id = 3, Name = "Mouse", Price = 30 });
        var context = store.CreateContext();

        var affordable = context.GetAll(item => item.Price < 25);

        var item = Assert.Single(affordable);
        item.Price = 20;
        Assert.Equal(1, context.SaveChanges());
        Assert.Equal(20, store.CreateContext().Get(item => item.Id == 1)!.Price);
    }

    [Fact]
    public void GetAllWithPredicate_RejectsNullPredicate()
    {
        using var store = new TestStore();

        Assert.Throws<ArgumentNullException>(() => store.CreateContext().GetAll(null!));
    }

    [Fact]
    public void GetAll_ReturnsEmptyAndGetReturnsNullWhenFileIsMissing()
    {
        using var store = new TestStore();
        var context = store.CreateContext();

        Assert.Empty(context.GetAll());
        Assert.Null(context.Get(item => item.Id == 1));
    }

    [Fact]
    public void SaveChanges_PersistsMultipleChangesTogether_AndReturnsAffectedCount()
    {
        using var store = new TestStore();
        store.WriteProducts(
            new Product { Id = 1, Name = "Mouse", Price = 10 },
            new Product { Id = 3, Name = "Old keyboard", Price = 40 });
        var context = store.CreateContext();
        var existing = context.Get(item => item.Id == 1)!;
        var removed = context.Get(item => item.Id == 3)!;
        existing.Price = 12;
        context.Add(new Product { Id = 2, Name = "Keyboard", Price = 50 });
        context.Remove(removed);

        Assert.Equal(3, context.SaveChanges());

        var persisted = store.CreateContext().GetAll();
        Assert.Equal(2, persisted.Count);
        Assert.Equal(12, persisted.Single(item => item.Id == 1).Price);
        Assert.Equal(50, persisted.Single(item => item.Id == 2).Price);
        Assert.DoesNotContain(persisted, item => item.Id == 3);
    }

    [Fact]
    public void SaveChanges_ReturnsZeroWhenNothingChanged()
    {
        using var store = new TestStore();
        store.WriteProducts(new Product { Id = 1, Name = "Mouse" });
        var context = store.CreateContext();
        context.GetAll();

        Assert.Equal(0, context.SaveChanges());
    }

    [Fact]
    public void SaveChanges_RejectsChangingTrackedId_AndPreservesFile()
    {
        using var store = new TestStore();
        store.WriteProducts(new Product { Id = 1, Name = "Mouse" });
        var context = store.CreateContext();
        var item = context.Get(item => item.Id == 1)!;
        item.Id = 2;

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Equal(1, store.CreateContext().GetAll().Single().Id);
    }

    [Fact]
    public void SaveChanges_ThrowsWhenTrackedItemWasRemovedExternally()
    {
        using var store = new TestStore();
        store.WriteProducts(new Product { Id = 1, Name = "Mouse" });
        var context = store.CreateContext();
        context.Get(item => item.Id == 1)!.Price = 3;
        File.WriteAllText(store.FilePath, "[]");

        Assert.Throws<KeyNotFoundException>(() => context.SaveChanges());
        Assert.Equal("[]", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Remove_QueuesDeletionUntilSaveChanges()
    {
        using var store = new TestStore();
        store.WriteProducts(
            new Product { Id = 1, Name = "Mouse" },
            new Product { Id = 2, Name = "Keyboard" });
        var context = store.CreateContext();
        var removed = context.Get(item => item.Id == 1)!;

        context.Remove(removed);

        Assert.Null(context.Get(item => item.Id == 1));
        Assert.Equal(2, store.CreateContext().GetAll().Count);
        Assert.Equal(1, context.SaveChanges());
        Assert.Equal(new[] { 2 }, store.CreateContext().GetAll().Select(item => item.Id));
        Assert.Equal(0, context.SaveChanges());
    }

    [Fact]
    public void Remove_DetachedEntityQueuesDeletion()
    {
        using var store = new TestStore();
        store.WriteProducts(new Product { Id = 5, Name = "Mouse" });
        var context = store.CreateContext();

        context.Remove(new Product { Id = 5, Name = "Detached" });

        Assert.Equal(1, context.SaveChanges());
        Assert.Empty(store.CreateContext().GetAll());
    }

    [Fact]
    public void Remove_AddedEntityCancelsPendingInsert()
    {
        using var store = new TestStore();
        var context = store.CreateContext();
        var item = new Product { Id = 5, Name = "Not persisted" };
        context.Add(item);
        context.Remove(item);

        Assert.Equal(0, context.SaveChanges());
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void Remove_ThrowsOnSaveWhenItemDoesNotExist()
    {
        using var store = new TestStore();
        var context = store.CreateContext();
        context.Remove(new Product { Id = 99 });

        Assert.Throws<KeyNotFoundException>(() => context.SaveChanges());
    }

    [Fact]
    public void Remove_RejectsNull()
    {
        using var store = new TestStore();

        Assert.Throws<ArgumentNullException>(() => store.CreateContext().Remove(null!));
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("[null]")]
    public void InvalidJson_IsReportedAndNotOverwritten(string json)
    {
        using var store = new TestStore();
        File.WriteAllText(store.FilePath, json);
        var context = store.CreateContext();

        Assert.Throws<JsonException>(() => context.GetAll());
        Assert.Throws<JsonException>(() => context.Add(new Product { Id = 1 }));
        Assert.Equal(json, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Constructor_RequiresPublicIntegerIdProperty()
    {
        using var store = new TestStore();

        Assert.Throws<InvalidOperationException>(() => new JsonContext<NoIdEntity>(store.DirectoryPath));
    }

    private sealed class TestStore : IDisposable
    {
        public TestStore()
        {
            DirectoryPath = Path.Combine(Path.GetTempPath(), "DotNetJsonDb.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
            FilePath = Path.Combine(DirectoryPath, $"{nameof(Product)}.json");
        }

        public string DirectoryPath { get; }
        public string FilePath { get; }

        public JsonContext<Product> CreateContext() => new(DirectoryPath);

        public void WriteProducts(params Product[] products) =>
            File.WriteAllText(FilePath, JsonSerializer.Serialize(products));

        public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
    }

    public sealed class Product
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
    }

    public sealed class NoIdEntity
    {
        public string Name { get; set; } = string.Empty;
    }
}
