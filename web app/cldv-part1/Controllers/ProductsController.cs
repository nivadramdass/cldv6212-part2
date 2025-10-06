// Controllers/ProductsController.cs (UPDATED: pagination + page size)
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using cldv_part1.Models;

namespace cldv_part1.Controllers
{
    public class ProductsController : Controller
    {
        private readonly ProductDataService _svc;
        public ProductsController(ProductDataService svc) => _svc = svc;

        [HttpGet]
        public async Task<IActionResult> Index(
            [FromQuery] FiltersDto filters,
            [FromQuery] string? categoryId,
            [FromQuery] string[]? keywords,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 12)
        {
            // force non-Area view lookup
            RouteData.Values["area"] = null;

            filters.CategoryId = categoryId ?? filters.CategoryId;
            filters.Keywords = (keywords ?? Array.Empty<string>()).ToList();

            var (cats, priceRange) = await _svc.GetCategoriesAndPriceRangeAsync(filters.CategoryId);
            var kws = await _svc.GetKeywordsAsync(filters.CategoryId);

            // default MaxPrice ONLY if user didn't supply it
            var userSuppliedMax = Request.Query.ContainsKey("maxPrice");
            if (!userSuppliedMax || filters.MaxPrice is null)
                filters.MaxPrice = priceRange.Max;

            // sanitize page size (allowed set)
            int[] allowed = new[] { 6, 12, 24, 48 };
            if (!allowed.Contains(pageSize)) pageSize = 12;

            // fetch & page
            var all = await _svc.GetProductsAsync(filters);
            var total = all.Count;
            var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
            page = Math.Clamp(page, 1, totalPages);

            var pageItems = all.Skip((page - 1) * pageSize).Take(pageSize).ToList();

            ViewBag.Page = page;
            ViewBag.PageSize = pageSize;
            ViewBag.TotalItems = total;
            ViewBag.TotalPages = totalPages;
            ViewBag.StartItem = total == 0 ? 0 : ((page - 1) * pageSize + 1);
            ViewBag.EndItem = Math.Min(page * pageSize, total);

            var vm = new ProductsIndexViewModel
            {
                Categories = cats,
                Keywords = kws,
                PriceRange = priceRange,
                Products = pageItems,
                Filters = filters
            };
            return View(vm); // /Views/Products/Index.cshtml
        }

        // ---------------------------
        // Create Product (no auth checks)
        // ---------------------------
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            RouteData.Values["area"] = null;
            ViewBag.Categories = await _svc.GetAllCategoriesAsync();
            return View(new ProductCreateDto()); // /Views/Products/Create.cshtml
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ProductCreateDto model, IFormFile? image)
        {
            RouteData.Values["area"] = null;

            if (string.IsNullOrWhiteSpace(model.CategoryId))
                ModelState.AddModelError(nameof(model.CategoryId), "Category is required.");
            if (string.IsNullOrWhiteSpace(model.Name))
                ModelState.AddModelError(nameof(model.Name), "Name is required.");

            if (!ModelState.IsValid)
            {
                ViewBag.Categories = await _svc.GetAllCategoriesAsync();
                return View(model);
            }

            try
            {
                var id = await _svc.CreateProductAsync(model, image);

                TempData["Flash"] = $"Product created (ID: {id}).";
                return RedirectToAction(nameof(Index), new { categoryId = model.CategoryId });
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, $"Failed to create product: {ex.Message}");
                ViewBag.Categories = await _svc.GetAllCategoriesAsync();
                return View(model);
            }
        }
        
        [HttpGet]
        public async Task<IActionResult> Edit(string id, string? returnUrl)
        {
            RouteData.Values["area"] = null;

            var p = await _svc.GetProductAsync(id);
            if (p is null) return NotFound();

            ViewBag.Categories = await _svc.GetAllCategoriesAsync();

            var vm = new ProductEditDto
            {
                Id          = p.Id,
                CategoryId  = p.CategoryId,
                Name        = p.Name,
                Price       = p.Price,
                Rating      = p.Rating,
                Description = p.Description,
                ImageUrl    = p.ImageUrl
            };
            ViewBag.ReturnUrl = returnUrl;
            return View(vm); // /Views/Products/Edit.cshtml
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(ProductEditDto model, IFormFile? image, string? returnUrl)
        {
            RouteData.Values["area"] = null;

            if (string.IsNullOrWhiteSpace(model.Id))
                ModelState.AddModelError(nameof(model.Id), "Invalid product id.");
            if (string.IsNullOrWhiteSpace(model.CategoryId))
                ModelState.AddModelError(nameof(model.CategoryId), "Category is required.");
            if (string.IsNullOrWhiteSpace(model.Name))
                ModelState.AddModelError(nameof(model.Name), "Name is required.");

            if (!ModelState.IsValid)
            {
                ViewBag.Categories = await _svc.GetAllCategoriesAsync();
                ViewBag.ReturnUrl  = returnUrl;
                return View(model);
            }

            try
            {
                await _svc.UpdateProductAsync(model, image, deleteExistingImage: false);
                TempData["Flash"] = $"Product “{model.Name}” updated.";
                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                    return LocalRedirect(returnUrl);
                return RedirectToAction(nameof(Index), new { categoryId = model.CategoryId });
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, $"Failed to update product: {ex.Message}");
                ViewBag.Categories = await _svc.GetAllCategoriesAsync();
                ViewBag.ReturnUrl  = returnUrl;
                return View(model);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(string id, string? returnUrl)
        {
            RouteData.Values["area"] = null;

            try
            {
                await _svc.DeleteProductAsync(id);
                TempData["Flash"] = "Product deleted.";
            }
            catch (Exception ex)
            {
                TempData["Flash"] = $"Delete failed: {ex.Message}";
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);

            return RedirectToAction(nameof(Index));
        }

    }
}
