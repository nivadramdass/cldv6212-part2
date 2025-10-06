using Azure;
using Azure.Data.Tables;

namespace cldv_part1.Models;
public class ProductEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "PRODUCT"; // or CategoryId as partition for scale
    public string RowKey { get; set; } = Guid.NewGuid().ToString(); // ProductId
    public string Name { get; set; }
    public string CategoryId { get; set; }
    public string CategoryName { get; set; }
    public string ImageUrl { get; set; } // blob URL (or SAS)
    public double Price { get; set; }
    public double Rating { get; set; }
    public string KeywordsCsv { get; set; } // "eco,new,hot"
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public ETag ETag { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
}