// Services/OrderDataService.cs  (REPLACE the whole file with this)
using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using Azure.Storage.Queues;

namespace cldv_part1.Models
{
    public class OrderDataService
    {
        private const string PK = "ORDER";
        private readonly TableClient _orders;
        private readonly QueueClient _ordersQueue;
        private readonly CustomerDataService _customers; // used to create a Guest customer

        public OrderDataService(TableServiceClient tableSvc, QueueServiceClient queueSvc, CustomerDataService customers)
        {
            _orders = tableSvc.GetTableClient("Orders");
            _ordersQueue = queueSvc.GetQueueClient("orders");
            _ordersQueue.CreateIfNotExists();

            _customers = customers;
        }

        /// <summary>
        /// Creates an order. If customerId is null/empty, a Guest customer is created and stored,
        /// and the order is linked to that Guest.
        /// </summary>
        public async Task<string> CreateOrderAsync(string? customerId, IEnumerable<CartItem> items)
        {
            // Ensure a customer exists; create a Guest on-the-fly if none was provided.
            string finalCustomerId, customerName, customerEmail;
            if (string.IsNullOrWhiteSpace(customerId))
            {
                var guest = await _customers.CreateGuestAsync();
                finalCustomerId = guest.Id;
                customerName    = guest.Name;
                customerEmail   = guest.Email;
            }
            else
            {
                // If you later have real customers, you could load them here.
                finalCustomerId = customerId;
                customerName    = "Customer";
                customerEmail   = "";
            }

            var id        = Guid.NewGuid().ToString();
            var createdAt = DateTimeOffset.UtcNow;
            var total     = items.Sum(i => i.Price * i.Qty);

            var order = new TableEntity
            {
                { "PartitionKey",  PK },
                { "RowKey",        id },
                { "CustomerId",    finalCustomerId },
                { "CustomerName",  customerName },
                { "CustomerEmail", customerEmail },
                { "ItemsJson",     JsonSerializer.Serialize(items) },
                { "Total",         (double)total },
                { "CreatedAt",     createdAt },
                { "Status",        "Created" }
            };

            await _orders.AddEntityAsync(order);

            // Queue message: notify of new order (include customer)
            var payload = new
            {
                type        = "NewOrder",
                orderId     = id,
                total,
                count       = items.Sum(i => i.Qty),
                customerId  = finalCustomerId,
                customer    = new { name = customerName, email = customerEmail },
                at          = createdAt
            };
            var msg = JsonSerializer.Serialize(payload);
            await _ordersQueue.SendMessageAsync(
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(msg)));

            return id;
        }

        public async Task<IReadOnlyList<TableEntity>> GetAllAsync()
        {
            var list = new List<TableEntity>();
            await foreach (var e in _orders.QueryAsync<TableEntity>($"PartitionKey eq '{PK}'"))
                list.Add(e);
            return list.OrderByDescending(e => e.GetDateTimeOffset("CreatedAt")).ToList();
        }

        public async Task<TableEntity?> GetByIdAsync(string id)
        {
            var resp = await _orders.GetEntityIfExistsAsync<TableEntity>(PK, id);
            return resp.HasValue ? resp.Value : null;
        }
    }
}
