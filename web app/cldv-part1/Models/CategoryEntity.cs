using Azure;
using Azure.Data.Tables;

namespace cldv_part1.Models;
public class CategoryEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "CATEGORY";
    public string RowKey { get; set; } = Guid.NewGuid().ToString(); // CategoryId
    public string Name { get; set; }
    public double SuggestedMinPrice { get; set; }
    public double SuggestedMaxPrice { get; set; }
    public ETag ETag { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
}