// Models/KeywordEntity.cs
using Azure;
using Azure.Data.Tables;

namespace cldv_part1.Models;
public class KeywordEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "KEYWORD";
    public string RowKey { get; set; } = Guid.NewGuid().ToString(); // KeywordId
    public string CategoryId { get; set; } // null/empty = global
    public string Label { get; set; }      // e.g. "eco", "new"
    public ETag ETag { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
}