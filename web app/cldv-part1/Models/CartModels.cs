// Models/CartModels.cs
using System.Text.Json;

namespace cldv_part1.Models
{
    public record CartItem(string ProductId, string Name, decimal Price, int Qty, string? ImageUrl);

    public static class SessionExtensions
    {
        public static void SetObject<T>(this ISession session, string key, T value)
            => session.SetString(key, JsonSerializer.Serialize(value));

        public static T? GetObject<T>(this ISession session, string key)
            => session.TryGetValue(key, out _) ? JsonSerializer.Deserialize<T>(session.GetString(key)!) : default;
    }
}
