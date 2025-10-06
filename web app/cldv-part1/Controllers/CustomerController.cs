// Controllers/CustomersController.cs
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using cldv_part1.Models;

namespace cldv_part1.Controllers
{
    public class CustomersController : Controller
    {
        private readonly CustomerDataService _svc;
        public CustomersController(CustomerDataService svc) => _svc = svc;

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            RouteData.Values["area"] = null;
            var customers = await _svc.GetAllAsync();
            return View(customers);
        }

        [HttpGet]
        public IActionResult Create()
        {
            RouteData.Values["area"] = null;
            return View(new CustomerUpsertDto());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CustomerUpsertDto model)
        {
            RouteData.Values["area"] = null;

            if (string.IsNullOrWhiteSpace(model.FirstName))
                ModelState.AddModelError(nameof(model.FirstName), "First name is required.");
            if (string.IsNullOrWhiteSpace(model.LastName))
                ModelState.AddModelError(nameof(model.LastName), "Last name is required.");
            if (!ModelState.IsValid) return View(model);

            await _svc.CreateAsync(model);
            TempData["Flash"] = "Customer created.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            RouteData.Values["area"] = null;

            var c = await _svc.GetByIdAsync(id);
            if (c is null) return RedirectToAction(nameof(Index));

            var vm = new CustomerUpsertDto
            {
                FirstName = c.FirstName,
                LastName  = c.LastName,
                Email     = c.Email,
                Phone     = c.Phone
            };
            ViewBag.Id = c.Id;
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, CustomerUpsertDto model)
        {
            RouteData.Values["area"] = null;

            if (string.IsNullOrWhiteSpace(model.FirstName))
                ModelState.AddModelError(nameof(model.FirstName), "First name is required.");
            if (string.IsNullOrWhiteSpace(model.LastName))
                ModelState.AddModelError(nameof(model.LastName), "Last name is required.");
            if (!ModelState.IsValid)
            {
                ViewBag.Id = id;
                return View(model);
            }

            await _svc.UpdateAsync(id, model);
            TempData["Flash"] = "Customer updated.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(string id)
        {
            RouteData.Values["area"] = null;

            await _svc.DeleteAsync(id);
            TempData["Flash"] = "Customer deleted.";
            return RedirectToAction(nameof(Index));
        }
    }
}
