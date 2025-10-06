// Controllers/CartController.cs
using Microsoft.AspNetCore.Mvc;
using cldv_part1.Models;

namespace cldv_part1.Controllers
{
    public class CartController : Controller
    {
        private const string CartKey = "cart";
        private readonly OrderDataService _orders;

        public CartController(OrderDataService orders) => _orders = orders;

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Add(string id, string name, decimal price, string? imageUrl)
        {
            var cart = HttpContext.Session.GetObject<List<CartItem>>(CartKey) ?? new List<CartItem>();
            var existing = cart.FirstOrDefault(c => c.ProductId == id);
            if (existing is null)
                cart.Add(new CartItem(id, name, price, 1, imageUrl));
            else
                cart[cart.IndexOf(existing)] = existing with { Qty = existing.Qty + 1 };

            HttpContext.Session.SetObject(CartKey, cart);
            TempData["Flash"] = $"Added {name} to cart.";
            return RedirectToAction("Index", "Products");
        }

        [HttpGet]
        public IActionResult Index()
        {
            var cart = HttpContext.Session.GetObject<List<CartItem>>(CartKey) ?? new List<CartItem>();
            return View(cart);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Remove(string id)
        {
            var cart = HttpContext.Session.GetObject<List<CartItem>>(CartKey) ?? new List<CartItem>();
            cart.RemoveAll(c => c.ProductId == id);
            HttpContext.Session.SetObject(CartKey, cart);
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Update(string id, int qty)
        {
            var cart = HttpContext.Session.GetObject<List<CartItem>>(CartKey) ?? new List<CartItem>();
            var i = cart.FindIndex(c => c.ProductId == id);
            if (i >= 0)
            {
                if (qty <= 0) cart.RemoveAt(i);
                else cart[i] = cart[i] with { Qty = qty };
            }
            HttpContext.Session.SetObject(CartKey, cart);
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Buy()
        {
            var cart = HttpContext.Session.GetObject<List<CartItem>>("cart") ?? new List<CartItem>();
            if (!cart.Any())
            {
                TempData["Flash"] = "Your cart is empty.";
                return RedirectToAction(nameof(Index));
            }

            // pass null so a Guest is created & stored, then linked to the order
            var orderId = await _orders.CreateOrderAsync(customerId: null, items: cart);

            HttpContext.Session.Remove("cart");
            TempData["Flash"] = $"Order placed. ID: {orderId}";
            return RedirectToAction("Index", "Products");
        }

    }
}
