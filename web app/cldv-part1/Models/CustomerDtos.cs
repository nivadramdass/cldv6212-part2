// Models/CustomerDtos.cs
namespace cldv_part1.Models
{
    public record CustomerDto(
        string Id,
        string FirstName,
        string LastName,
        string Email,
        string Phone,
        System.DateTimeOffset CreatedAt
    );

    public class CustomerUpsertDto
    {
        public string? FirstName { get; set; }
        public string? LastName  { get; set; }
        public string? Email     { get; set; }
        public string? Phone     { get; set; }
    }
}
