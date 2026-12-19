# DotNetJsonDb

A lightweight C# library for storing objects in JSON files with basic CRUD operations.

## Getting Started

Install the package from NuGet: `DotNetJsonDb`.

## Usage

```csharp
using DotNetJsonDb;

var context = new JsonContext<Product>("data");
var product = new Product { Id = 1, Name = "T-Shirt", Price = 19.99m };

context.Add(product);
context.SaveChanges();

var retrievedProduct = context.Get(p => p.Id == product.Id); // null if not found
var shirt = context.Get(p => p.Name == "T-Shirt"); // first match, or null
var hasAffordableProducts = context.Any(p => p.Price < 25m);
var affordablePrices = context.Select(p => p.Price < 25m, p => p.Price);
var affordableProducts = context.GetAll(p => p.Price < 25m); // all matches
if (retrievedProduct is not null)
{
    retrievedProduct.Price = 24.99m;
    context.SaveChanges();
}

var allProducts = context.GetAll();
context.Remove(product);
context.SaveChanges();

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
}
```

`Add` assigns the next integer `Id` when the item's ID is zero. You can also supply an explicit unique ID. Added items are queued until `SaveChanges()`. `Get` and `GetAll` track loaded objects in that context, so you can edit a returned object and persist it with `SaveChanges()`. `Remove(entity)` marks an item for deletion. `SaveChanges()` writes additions, updates, and deletions together and returns the number of affected items. It does not support changing an item's `Id` after adding or loading it. `GetAll` returns an empty list and `Get` returns `null` when the data file does not exist. Operations within one process are synchronized and writes use a temporary file before replacing the data file; separate processes writing to the same file are not coordinated. Malformed JSON is reported and left untouched.

`Get(predicate)` returns the first matching item, `GetAll(predicate)` returns every match, `Any(predicate)` checks whether a match exists, and `Select(predicate, selector)` returns projected values for matching items. These operations run in memory after the JSON file is read.
