namespace cldv_part1.Models;
public class ProductCreateDto
{
    public string CategoryId { get; set; } = "";
    public string? CategoryName { get; set; } // will be filled from selected category
    public string Name { get; set; } = "";
    public double Price { get; set; }
    public double Rating { get; set; } = 0.0;        // optional
    public string KeywordsCsv { get; set; } = "";    // e.g. "new,eco,4k"
    public string? ImageBlobName { get; set; }       // set after upload, e.g. "tvs/oled55.jpg"
}
