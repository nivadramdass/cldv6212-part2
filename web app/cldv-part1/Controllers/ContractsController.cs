using System;
using System.IO;
using System.Threading.Tasks;
using Azure;
using Azure.Data.Tables;
using Azure.Storage.Files.Shares;
using Azure.Storage.Files.Shares.Models;
using Azure.Storage.Sas;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace cldv_part1.Controllers
{
    public class ContractsController : Controller
    {
        private readonly TableServiceClient _tableSvc;
        private readonly ShareServiceClient _shareSvc;

        private const string ShareName = "dummy-contracts";
        private const string CustomerPartition = "CUSTOMER";

        public ContractsController(TableServiceClient tableSvc, ShareServiceClient shareSvc)
        {
            _tableSvc = tableSvc;
            _shareSvc = shareSvc;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var customerId = EnsureGuestId();

            var customers = _tableSvc.GetTableClient("Customers");
            await customers.CreateIfNotExistsAsync();

            var existing = await customers.GetEntityIfExistsAsync<TableEntity>(CustomerPartition, customerId);
            TableEntity? model = existing.HasValue ? existing.Value : null;

            if (model is not null)
            {
                var path = model.GetString("ContractFilePath");
                if (!string.IsNullOrWhiteSpace(path))
                {
                    var url = await BuildDownloadUriAsync(ShareName, path);
                    if (url is not null) ViewBag.DownloadUrl = url.ToString();
                }
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Upload(IFormFile? doc)
        {
            if (doc is null || doc.Length == 0)
            {
                TempData["FlashError"] = "Please choose a file to upload.";
                return RedirectToAction(nameof(Index));
            }

            var customerId = EnsureGuestId();

            var share = _shareSvc.GetShareClient(ShareName);
            await share.CreateIfNotExistsAsync();

            var dir = share.GetDirectoryClient(customerId);
            await dir.CreateIfNotExistsAsync();

            var baseName = Path.GetFileNameWithoutExtension(doc.FileName)
                .Replace(" ", "-").Replace("/", "-").Replace("\\", "-")
                .ToLowerInvariant();
            var ext = Path.GetExtension(doc.FileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".pdf";

            var fileName = $"{baseName}{ext}";
            var file = dir.GetFileClient(fileName);
            if (await file.ExistsAsync())
            {
                fileName = $"{baseName}-{Guid.NewGuid():N}{ext}";
                file = dir.GetFileClient(fileName);
            }

            using (var s = doc.OpenReadStream())
            {
                await file.CreateAsync(s.Length);
                await file.UploadRangeAsync(new HttpRange(0, s.Length), s);
            }

            var customers = _tableSvc.GetTableClient("Customers");
            await customers.CreateIfNotExistsAsync();

            var entity = new TableEntity(CustomerPartition, customerId)
            {
                ["Name"]               = "Guest",
                ["ContractFileShare"]  = ShareName,
                ["ContractFilePath"]   = $"{customerId}/{fileName}",
                ["ContractUploadedAt"] = DateTimeOffset.UtcNow,
                ["ContractStatus"]     = "Uploaded"
            };
            await customers.UpsertEntityAsync(entity, TableUpdateMode.Merge);

            TempData["Flash"] = "Contract uploaded successfully.";
            return RedirectToAction(nameof(Index));
        }

        // ---------- helpers ----------

        private string EnsureGuestId()
        {
            var id = HttpContext.Session?.GetString("CustomerId");
            if (string.IsNullOrWhiteSpace(id))
            {
                if (!Request.Cookies.TryGetValue("guestId", out id) || string.IsNullOrWhiteSpace(id))
                {
                    id = "guest-" + Guid.NewGuid().ToString("N");
                    Response.Cookies.Append("guestId", id, new CookieOptions
                    {
                        HttpOnly = true,
                        Secure = true,
                        SameSite = SameSiteMode.Lax,
                        Expires = DateTimeOffset.UtcNow.AddDays(30)
                    });
                }
                HttpContext.Session?.SetString("CustomerId", id);
            }
            return id!;
        }

        private async Task<Uri?> BuildDownloadUriAsync(string shareName, string path)
        {
            var share = _shareSvc.GetShareClient(shareName);

            // Resolve the file client via directories (never call share.GetFileClient)
            var file = GetFileClientFromPath(share, path);
            if (!await file.ExistsAsync()) return null;

            // Prefer generating a short-lived SAS when we have a shared key
            if (file.CanGenerateSasUri)
            {
                Uri sas = file.GenerateSasUri(ShareFileSasPermissions.Read, DateTimeOffset.UtcNow.AddHours(1));
                return sas;
            }

            // Reuse service SAS if ShareServiceClient was built with SAS
            // Build https://<acct>.file.core.windows.net/<share>/<path>?<sv=...>
            Uri serviceUri = _shareSvc.Uri;                              // may include ?sv=...
            Uri baseNoQuery = new UriBuilder(serviceUri) { Query = null }.Uri!; // '!' silences nullable warning
            string filePath = $"{shareName}/{path.TrimStart('/')}";
            string fullUriString = $"{baseNoQuery.AbsoluteUri.TrimEnd('/')}/{filePath}";
            Uri full = new Uri(fullUriString);
            string q = serviceUri.Query ?? string.Empty;                  // be explicit for nullable flow
            return string.IsNullOrEmpty(q) ? full : new Uri(fullUriString + q);
        }

        private static ShareFileClient GetFileClientFromPath(ShareClient share, string path)
        {
            path = (path ?? string.Empty).Trim('/');

            if (!path.Contains('/'))
            {
                var root = share.GetRootDirectoryClient();
                return root.GetFileClient(path);
            }

            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

            // first segment can be a top-level dir; walk down
            var dir = share.GetDirectoryClient(parts[0]);
            for (int i = 1; i < parts.Length - 1; i++)
            {
                dir = dir.GetSubdirectoryClient(parts[i]);
            }

            var fileName = parts[^1];
            return dir.GetFileClient(fileName);
        }
    }
}
