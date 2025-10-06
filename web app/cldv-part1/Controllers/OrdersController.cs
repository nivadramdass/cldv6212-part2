// Controllers/OrdersController.cs (admin list + details; no auth while you’re unauthenticated)
using Microsoft.AspNetCore.Mvc;
using cldv_part1.Models;

namespace cldv_part1.Controllers
{
    public class OrdersController : Controller
    {
        private readonly OrderDataService _svc;
        public OrdersController(OrderDataService svc) => _svc = svc;

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            RouteData.Values["area"] = null;
            var orders = await _svc.GetAllAsync();
            return View(orders);
        }

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            RouteData.Values["area"] = null;
            var e = await _svc.GetByIdAsync(id);
            if (e is null) return RedirectToAction(nameof(Index));
            return View(e);
        }
    }
}
