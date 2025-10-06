// Services/ProductDataService.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Azure;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Azure.Storage.Queues;
using Microsoft.AspNetCore.Http;

namespace cldv_part1.Models
{
    public class ProductDataService
    {



        private readonly TableClient _products;
        private readonly TableClient _categories;
        private readonly BlobContainerClient _images;
        private readonly QueueClient? _eventsQueue; // optional; if not registered, messages are skipped

        // Fallback constructor (no queue). DI will use this if QueueServiceClient isn't registered.
        public ProductDataService(TableServiceClient tableSvc, BlobServiceClient blobSvc)
            : this(tableSvc, blobSvc, queueSvc: null)
        {
        }

        // Greedy constructor (uses queue if available)
        public ProductDataService(TableServiceClient tableSvc, BlobServiceClient blobSvc, QueueServiceClient? queueSvc)
        {
            _products = tableSvc.GetTableClient("Products");
            _categories = tableSvc.GetTableClient("Categories");
            _images = blobSvc.GetBlobContainerClient("product-images");

            if (queueSvc is not null)
            {
                _eventsQueue = queueSvc.GetQueueClient("inventory-events");
                _eventsQueue.CreateIfNotExists();
            }
        }

        // -----------------------------
        // Public browse helpers
        // -----------------------------
        public async Task<(IReadOnlyList<CategoryDto>, (int Min, int Max))> GetCategoriesAndPriceRangeAsync(string? categoryId)
        {
            var categories = new List<CategoryDto>();
            await foreach (var e in _categories.QueryAsync<TableEntity>(x => x.PartitionKey == "CATEGORY"))
            {
                categories.Add(new CategoryDto(e.RowKey, e.GetString("Name") ?? e.RowKey));
            }

            var prices = new List<int>();
            await foreach (var e in _products.QueryAsync<TableEntity>(
                string.IsNullOrEmpty(categoryId) ? null : $"PartitionKey eq '{categoryId}'"))
            {
                if (e.TryGetValue("Price", out var val) && val is double d)
                    prices.Add((int)d);
            }

            var min = prices.Any() ? prices.Min() : 0;
            var max = prices.Any() ? prices.Max() : 10000;
            return (categories, (min, max));
        }

        public async Task<IReadOnlyList<string>> GetKeywordsAsync(string? categoryId)
        {
            var kws = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            await foreach (var e in _products.QueryAsync<TableEntity>(
                string.IsNullOrEmpty(categoryId) ? null : $"PartitionKey eq '{categoryId}'"))
            {
                var csv = e.GetString("KeywordsCsv");
                if (!string.IsNullOrEmpty(csv))
                {
                    foreach (var k in csv.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        kws.Add(k.Trim());
                }
            }
            return kws.ToList();
        }

        public async Task<IReadOnlyList<ProductDto>> GetProductsAsync(FiltersDto filters)
        {
            var result = new List<ProductDto>();

            await foreach (var e in _products.QueryAsync<TableEntity>(
                string.IsNullOrEmpty(filters.CategoryId) ? null : $"PartitionKey eq '{filters.CategoryId}'"))
            {
                var price = e.GetDouble("Price") ?? 0.0;
                if (filters.MaxPrice.HasValue && price > filters.MaxPrice.Value)
                    continue;

                var name = e.GetString("Name") ?? "";
                if (!string.IsNullOrEmpty(filters.Query) &&
                    !name.Contains(filters.Query, StringComparison.OrdinalIgnoreCase))
                    continue;

                var kwCsv = e.GetString("KeywordsCsv") ?? "";
                if (filters.Keywords != null && filters.Keywords.Any())
                {
                    var prodKws = kwCsv.Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(k => k.Trim()).ToList();
                    if (!filters.Keywords.Any(k => prodKws.Contains(k, StringComparer.OrdinalIgnoreCase)))
                        continue;
                }

                var blobName = e.GetString("ImageBlobName") ?? "";
                result.Add(new ProductDto(
                    Id: e.RowKey,
                    Name: name,
                    CategoryName: e.GetString("CategoryName") ?? "",
                    ImageUrl: BuildImageUrl(blobName),
                    Price: Convert.ToDecimal(price),
                    Rating: e.GetDouble("Rating") ?? 0.0
                ));
            }

            result = filters.Sort switch
            {
                "price_asc" => result.OrderBy(p => p.Price).ToList(),
                "price_desc" => result.OrderByDescending(p => p.Price).ToList(),
                "rating" => result.OrderByDescending(p => p.Rating).ToList(),
                _ => result.OrderByDescending(p => p.Id).ToList()
            };

            return result;
        }

        // -----------------------------
        // Admin create
        // -----------------------------
        public async Task<string> CreateProductAsync(ProductCreateDto dto, IFormFile? imageFile)
        {
            // 1) Resolve category name (matches seeding)
            var catName = dto.CategoryName;
            if (string.IsNullOrWhiteSpace(catName))
            {
                var cat = await _categories.GetEntityIfExistsAsync<TableEntity>(
                    partitionKey: "CATEGORY", rowKey: dto.CategoryId);
                catName = cat.HasValue ? cat.Value.GetString("Name") : "Misc";
            }

            // 2) Upload image: try sanitized user filename first; if exists, rename with GUID
            string? blobName = dto.ImageBlobName;

            if (imageFile is not null && imageFile.Length > 0)
            {
                var categoryPath = (dto.CategoryId ?? "uncategorized").Trim('/');

                var origFile = Path.GetFileName(imageFile.FileName);
                var safeBase = Path.GetFileNameWithoutExtension(origFile)
                                .Replace(" ", "-")
                                .Replace("/", "-")
                                .Replace("\\", "-")
                                .ToLowerInvariant();
                var ext = Path.GetExtension(origFile).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";

                var candidate = $"{categoryPath}/{safeBase}{ext}";

                await SendEventAsync(new { type = "UploadingImage", image = candidate, at = DateTimeOffset.UtcNow });

                using var ms = new MemoryStream();
                await imageFile.CopyToAsync(ms);
                ms.Position = 0;

                var candidateClient = _images.GetBlobClient(candidate);
                try
                {
                    await candidateClient.UploadAsync(
                        ms,
                        new BlobUploadOptions
                        {
                            Conditions = new BlobRequestConditions { IfNoneMatch = new ETag("*") }
                        });
                    blobName = candidate; // saved with user-provided name (sanitized)

                    await SendEventAsync(new { type = "ImageStored", image = blobName, at = DateTimeOffset.UtcNow });
                }
                catch (RequestFailedException ex) when (ex.Status == 409)
                {
                    // Name already exists -> rename only now
                    ms.Position = 0;
                    var renamed = $"{categoryPath}/{safeBase}-{Guid.NewGuid():N}{ext}";
                    var renamedClient = _images.GetBlobClient(renamed);
                    await renamedClient.UploadAsync(ms, overwrite: true);
                    blobName = renamed;

                    await SendEventAsync(new { type = "ImageStored", image = blobName, at = DateTimeOffset.UtcNow, note = "renamed due to conflict" });
                }
            }

            // 3) Insert into Products table
            var id = Guid.NewGuid().ToString();
            var entity = new TableEntity
            {
                { "PartitionKey",  dto.CategoryId },
                { "RowKey",        id },
                { "Name",          dto.Name },
                { "CategoryName",  catName ?? "Misc" },
                { "Price",         Convert.ToDouble(dto.Price) },
                { "Rating",        dto.Rating },
                { "KeywordsCsv",   dto.KeywordsCsv ?? "" },
                { "ImageBlobName", blobName ?? "" },
                { "CreatedAt",     DateTimeOffset.UtcNow }
            };

            await _products.AddEntityAsync(entity);

            await SendEventAsync(new { type = "ProductCreated", productId = id, name = dto.Name, categoryId = dto.CategoryId, at = DateTimeOffset.UtcNow });

            return id;
        }

        // -----------------------------
        // Admin: load categories for dropdown
        // -----------------------------
        public async Task<List<CategoryDto>> GetAllCategoriesAsync()
        {
            var list = new List<CategoryDto>();
            await foreach (var e in _categories.QueryAsync<TableEntity>(x => x.PartitionKey == "CATEGORY"))
            {
                var id = e.RowKey;
                var name = e.GetString("Name") ?? id;
                list.Add(new CategoryDto(id, name));
            }
            return list.OrderBy(t => t.Name).ToList();
        }


        // -----------------------------
        // Helpers
        // -----------------------------
        private string BuildImageUrl(string? blobName)
        {
            if (string.IsNullOrWhiteSpace(blobName)) return "/Content/Images/productIcon.svg";

            var blob = _images.GetBlobClient(blobName);

            if (blob.CanGenerateSasUri)
            {
                var sas = new BlobSasBuilder(BlobSasPermissions.Read, DateTimeOffset.UtcNow.AddDays(7))
                {
                    BlobContainerName = _images.Name,
                    BlobName = blobName,
                    Resource = "b"
                };
                return blob.GenerateSasUri(sas).ToString();
            }

            return blob.Uri.ToString();
        }

        private async Task SendEventAsync(object evt)
        {
            if (_eventsQueue is null) return; // queue not configured; skip

            var json = JsonSerializer.Serialize(evt);
            var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
            await _eventsQueue.SendMessageAsync(base64);
        }
        
        // -----------------------------
        // Admin: get single product (by RowKey only)
        // -----------------------------
        public async Task<ProductEditDto?> GetProductAsync(string id)
        {
            await foreach (var e in _products.QueryAsync<TableEntity>($"RowKey eq '{id}'"))
            {
                var blobName = e.GetString("ImageBlobName") ?? "";
                return new ProductEditDto
                {
                    Id           = e.RowKey,
                    CategoryId   = e.PartitionKey,
                    Name         = e.GetString("Name") ?? "",
                    Price        = Convert.ToDecimal(e.GetDouble("Price") ?? 0.0),
                    Rating       = e.GetDouble("Rating") ?? 0.0,
                    Description  = e.GetString("Description"),
                    CategoryName = e.GetString("CategoryName") ?? e.PartitionKey,
                    ImageBlobName= blobName,
                    ImageUrl     = BuildImageUrl(blobName)
                };
            }
            return null;
        }

        // -----------------------------
        // Admin: update (handles optional image replace and category move)
        // -----------------------------
        public async Task UpdateProductAsync(ProductEditDto model, IFormFile? newImage, bool deleteExistingImage = false)
        {
            // 1) Load current entity
            TableEntity? current = null;
            await foreach (var e in _products.QueryAsync<TableEntity>($"RowKey eq '{model.Id}'"))
            {
                current = e; break;
            }
            if (current is null) throw new InvalidOperationException("Product not found.");

            var oldPk   = current.PartitionKey;
            var rowKey  = current.RowKey;
            var created = current.GetDateTimeOffset("CreatedAt") ?? DateTimeOffset.UtcNow;
            var oldBlob = current.GetString("ImageBlobName") ?? "";

            // 2) If new image provided, upload and optionally delete old
            string? newBlobName = oldBlob;
            if (newImage is not null && newImage.Length > 0)
            {
                // similar naming to CreateProductAsync
                var categoryPath = (model.CategoryId ?? "uncategorized").Trim('/');
                var origFile = Path.GetFileName(newImage.FileName);
                var safeBase = Path.GetFileNameWithoutExtension(origFile)
                                .Replace(" ", "-").Replace("/", "-").Replace("\\", "-")
                                .ToLowerInvariant();
                var ext = Path.GetExtension(origFile).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";

                var candidate = $"{categoryPath}/{safeBase}{ext}";
                using var ms = new MemoryStream();
                await newImage.CopyToAsync(ms);
                ms.Position = 0;

                var candidateClient = _images.GetBlobClient(candidate);
                try
                {
                    await candidateClient.UploadAsync(
                        ms,
                        new BlobUploadOptions { Conditions = new BlobRequestConditions { IfNoneMatch = new ETag("*") } });
                    newBlobName = candidate;
                }
                catch (RequestFailedException ex) when (ex.Status == 409)
                {
                    ms.Position = 0;
                    var renamed = $"{categoryPath}/{safeBase}-{Guid.NewGuid():N}{ext}";
                    await _images.GetBlobClient(renamed).UploadAsync(ms, overwrite: true);
                    newBlobName = renamed;
                }

                if (deleteExistingImage && !string.IsNullOrWhiteSpace(oldBlob))
                {
                    try { await _images.DeleteBlobIfExistsAsync(oldBlob); } catch { /* ignore */ }
                }
            }

            // 3) Resolve category name for the (possibly new) category
            string? catName = null;
            var cat = await _categories.GetEntityIfExistsAsync<TableEntity>("CATEGORY", model.CategoryId);
            catName = cat.HasValue ? cat.Value.GetString("Name") : "Misc";

            // 4) Build updated entity
            TableEntity updated = new TableEntity
            {
                { "PartitionKey",  model.CategoryId },
                { "RowKey",        rowKey },
                { "Name",          model.Name },
                { "CategoryName",  catName ?? "Misc" },
                { "Price",         Convert.ToDouble(model.Price) },
                { "Rating",        model.Rating },
                { "KeywordsCsv",   current.GetString("KeywordsCsv") ?? "" }, // keep whatever was there
                { "ImageBlobName", newBlobName ?? "" },
                { "CreatedAt",     created },
                { "Description",   model.Description ?? "" }
            };

            // 5) If category changed, we must INSERT in new partition and DELETE old (PK is immutable)
            if (!string.Equals(oldPk, model.CategoryId, StringComparison.Ordinal))
            {
                await _products.AddEntityAsync(updated);
                await _products.DeleteEntityAsync(partitionKey: oldPk, rowKey: rowKey, ETag.All);
            }
            else
            {
                await _products.UpsertEntityAsync(updated, TableUpdateMode.Replace);
            }

            await SendEventAsync(new { type = "ProductUpdated", productId = rowKey, fromCategory = oldPk, toCategory = model.CategoryId, at = DateTimeOffset.UtcNow });
        }

        // -----------------------------
        // Admin: delete (and optionally image)
        // -----------------------------
        public async Task DeleteProductAsync(string id, bool deleteImage = true)
        {
            TableEntity? e = null;
            await foreach (var x in _products.QueryAsync<TableEntity>($"RowKey eq '{id}'"))
            {
                e = x; break;
            }
            if (e is null) return;

            var pk = e.PartitionKey;
            var blob = e.GetString("ImageBlobName");

            await _products.DeleteEntityAsync(pk, id, ETag.All);

            if (deleteImage && !string.IsNullOrWhiteSpace(blob))
            {
                try { await _images.DeleteBlobIfExistsAsync(blob); } catch { /* ignore */ }
            }

            await SendEventAsync(new { type = "ProductDeleted", productId = id, categoryId = pk, at = DateTimeOffset.UtcNow });
        }

    }
}
