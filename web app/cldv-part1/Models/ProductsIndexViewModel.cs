namespace cldv_part1.Models;
public class ProductsIndexViewModel
{
    public required IReadOnlyList<CategoryDto> Categories { get; init; }
    public required IReadOnlyList<string> Keywords { get; init; }
    public required (int Min, int Max) PriceRange { get; init; }
    public required IReadOnlyList<ProductDto> Products { get; init; }
    public required FiltersDto Filters { get; init; }
}

public record CategoryDto(string Id, string Name);
public record ProductDto(string Id, string Name, string CategoryName, string ImageUrl, decimal Price, double Rating);

public class FiltersDto
{
    public string? CategoryId { get; set; }
    public string? Query { get; set; }
    public string Sort { get; set; } = "new"; // new|price_asc|price_desc|rating
    public int? MaxPrice { get; set; } = 10000;
    public List<string>? Keywords { get; set; }
}
