namespace cldv_part1.Models
{
    public class ProductEditDto
    {
        public string Id { get; set; } = default!;
        public string CategoryId { get; set; } = default!;
        public string Name { get; set; } = default!;
        public decimal Price { get; set; }
        public double Rating { get; set; }
        public string? Description { get; set; }
        public string? ImageUrl { get; set; }

        // Useful internally (not bound by the Edit form)
        public string? CategoryName { get; set; }
        public string? ImageBlobName { get; set; }
    }
}
