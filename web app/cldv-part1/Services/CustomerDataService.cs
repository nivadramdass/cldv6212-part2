// Services/CustomerDataService.cs
// Uses "Customers" table ensured in seeding. :contentReference[oaicite:0]{index=0}
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Azure;
using Azure.Data.Tables;

namespace cldv_part1.Models
{
    public class CustomerDataService
    {
        private const string PK = "CUSTOMER";
        private readonly TableClient _customers;

        public CustomerDataService(TableServiceClient tableSvc)
        {
            _customers = tableSvc.GetTableClient("Customers");
        }

        public async Task<IReadOnlyList<CustomerDto>> GetAllAsync()
        {
            var list = new List<CustomerDto>();
            await foreach (var e in _customers.QueryAsync<TableEntity>($"PartitionKey eq '{PK}'"))
            {
                list.Add(new CustomerDto(
                    Id: e.RowKey,
                    FirstName: e.GetString("FirstName") ?? "",
                    LastName:  e.GetString("LastName")  ?? "",
                    Email:     e.GetString("Email")     ?? "",
                    Phone:     e.GetString("Phone")     ?? "",
                    CreatedAt: e.GetDateTimeOffset("CreatedAt") ?? DateTimeOffset.MinValue
                ));
            }
            return list.OrderBy(c => c.LastName).ThenBy(c => c.FirstName).ToList();
        }

        public async Task<CustomerDto?> GetByIdAsync(string id)
        {
            var resp = await _customers.GetEntityIfExistsAsync<TableEntity>(PK, id);
            if (!resp.HasValue) return null;
            var e = resp.Value;
            return new CustomerDto(
                Id: e.RowKey,
                FirstName: e.GetString("FirstName") ?? "",
                LastName:  e.GetString("LastName")  ?? "",
                Email:     e.GetString("Email")     ?? "",
                Phone:     e.GetString("Phone")     ?? "",
                CreatedAt: e.GetDateTimeOffset("CreatedAt") ?? DateTimeOffset.MinValue
            );
        }

        public async Task<string> CreateAsync(CustomerUpsertDto dto)
        {
            var id = Guid.NewGuid().ToString();
            var entity = new TableEntity
            {
                { "PartitionKey", PK },
                { "RowKey",       id },
                { "FirstName",    dto.FirstName ?? "" },
                { "LastName",     dto.LastName  ?? "" },
                { "Email",        dto.Email     ?? "" },
                { "Phone",        dto.Phone     ?? "" },
                { "CreatedAt",    DateTimeOffset.UtcNow }
            };
            await _customers.AddEntityAsync(entity);
            return id;
        }

        public async Task UpdateAsync(string id, CustomerUpsertDto dto)
        {
            var resp = await _customers.GetEntityIfExistsAsync<TableEntity>(PK, id);
            if (!resp.HasValue) throw new InvalidOperationException("Customer not found.");

            var e = resp.Value;
            e["FirstName"] = dto.FirstName ?? "";
            e["LastName"]  = dto.LastName  ?? "";
            e["Email"]     = dto.Email     ?? "";
            e["Phone"]     = dto.Phone     ?? "";

            await _customers.UpdateEntityAsync(e, ETag.All, TableUpdateMode.Replace);
        }

        public async Task DeleteAsync(string id)
            => await _customers.DeleteEntityAsync(PK, id);

        public async Task<(string Id, string Name, string Email)> CreateGuestAsync()
        {
            // Ensure you have: private readonly TableClient _customers; set in the ctor as GetTableClient("Customers")
            var id   = Guid.NewGuid().ToString();
            var name = $"Guest-{id[..8]}";
            var email = $"guest+{id[..8]}@abcretail.local";

            var entity = new Azure.Data.Tables.TableEntity
            {
                { "PartitionKey", "CUSTOMER" },
                { "RowKey",       id },
                { "Name",         name },
                { "Email",        email },
                { "Type",         "Guest" },
                { "CreatedAt",    DateTimeOffset.UtcNow }
            };

            await _customers.AddEntityAsync(entity);
            return (id, name, email);
        }
    }
}
