using DotNetJsonDb;
using Example;

// Create a context instance specifying the base path for data files
var context = new JsonContext<Product>("data");

// Add a new product
var product = new Product { Id = 1 ,Name = "T-Shirt", Price = 19.99m };
context.Add(product);
context.SaveChanges();

// Get a product by ID
var retrievedProduct = context.Get(p => p.Id == product.Id);

// Update the product
if (retrievedProduct is not null)
{
    retrievedProduct.Price = 24.99m;
    context.SaveChanges();
}

// Get all products
var allProducts = context.GetAll();

// Remove a product
context.Remove(product);
context.SaveChanges();
