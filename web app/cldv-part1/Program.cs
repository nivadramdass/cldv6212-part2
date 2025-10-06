using System.IO;
using Azure;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Azure.Storage.Files.Shares;
using Microsoft.Extensions.FileProviders;

using cldv_part1.Models;

var builder = WebApplication.CreateBuilder(args);

// MVC + Session
builder.Services.AddControllersWithViews();
builder.Services.AddSession(o =>
{
    o.Cookie.IsEssential = true;
    o.IdleTimeout = TimeSpan.FromHours(2);
});

// ---- Resolve Storage connection string from EVERY likely place ----
var storage =
    builder.Configuration.GetConnectionString("Storage")                  // ConnectionStrings:Storage
    ?? builder.Configuration["Storage"]                                   // App Setting "Storage"
    ?? Environment.GetEnvironmentVariable("CUSTOMCONNSTR_Storage")        // Connection strings tab (Type=Custom)
    ?? Environment.GetEnvironmentVariable("ConnectionStrings__Storage");  // App Settings (flattened)

if (string.IsNullOrWhiteSpace(storage))
    throw new InvalidOperationException("Storage connection not found (add ConnectionStrings:Storage or a Custom connection string named 'Storage').");

// ---- Build clients (supports AccountKey or SAS bundle) ----
var clients = BuildStorageClients(storage);

// DI: share the service clients
builder.Services.AddSingleton(clients.Table);
builder.Services.AddSingleton(clients.Blob);
builder.Services.AddSingleton(clients.Queue);
builder.Services.AddSingleton(clients.Share);

// App services
builder.Services.AddScoped<ProductDataService>();
builder.Services.AddSingleton<CustomerDataService>();
builder.Services.AddSingleton<OrderDataService>();

// Image options
builder.Services.Configure<ProductImageOptions>(builder.Configuration.GetSection("ProductImages"));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// wwwroot
app.UseStaticFiles();

// Optional /Content mapping
var contentPath = Path.Combine(builder.Environment.ContentRootPath, "Content");
if (Directory.Exists(contentPath))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(contentPath),
        RequestPath = "/Content"
    });
}

app.UseRouting();
app.UseSession();
app.UseAuthorization();

// Diagnostics (optional)
app.MapGet("/healthz", () => Results.Ok(new { ok = true, now = DateTimeOffset.UtcNow }));
app.MapGet("/configz", () => Results.Ok(new
{
    table = clients.Table.Uri,
    blob = clients.Blob.Uri,
    queue = clients.Queue.Uri,
    file = clients.Share.Uri
}));

// Routes
app.MapAreaControllerRoute(
    name: "admin",
    areaName: "Admin",
    pattern: "Admin/{controller=Dashboard}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();


// ---------------- helpers ----------------

static (TableServiceClient Table, BlobServiceClient Blob, QueueServiceClient Queue, ShareServiceClient Share)
    BuildStorageClients(string storage)
{
    // 1) Account key connection string?
    if (storage.Contains("AccountKey=", StringComparison.OrdinalIgnoreCase))
    {
        return (
            new TableServiceClient(storage),
            new BlobServiceClient(storage),
            new QueueServiceClient(storage),
            new ShareServiceClient(storage)
        );
    }

    // 2) SAS bundle expected
    if (!storage.Contains("SharedAccessSignature=", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Storage string must contain AccountKey=... OR SharedAccessSignature=...");

    string? tableEndpoint = GetPart(storage, "TableEndpoint");
    string? blobEndpoint  = GetPart(storage, "BlobEndpoint");
    string? queueEndpoint = GetPart(storage, "QueueEndpoint");
    string? fileEndpoint  = GetPart(storage, "FileEndpoint");
    string? sas           = GetPart(storage, "SharedAccessSignature");

    if (string.IsNullOrWhiteSpace(tableEndpoint) ||
        string.IsNullOrWhiteSpace(blobEndpoint) ||
        string.IsNullOrWhiteSpace(queueEndpoint) ||
        string.IsNullOrWhiteSpace(sas))
        throw new InvalidOperationException("SAS bundle must include TableEndpoint, BlobEndpoint, QueueEndpoint, and SharedAccessSignature.");

    // MUST include Object resource type
    if (sas.Contains("srt=", StringComparison.OrdinalIgnoreCase) &&
        !sas.Contains("o", StringComparison.Ordinal))
        throw new InvalidOperationException("Account SAS is missing resource type 'o' (object). Regenerate with srt=sco.");

    // Normalize inputs
    tableEndpoint = tableEndpoint.Trim();
    blobEndpoint  = blobEndpoint.Trim();
    queueEndpoint = queueEndpoint.Trim();
    fileEndpoint  = fileEndpoint?.Trim();
    sas           = sas.Trim();
    if (sas.StartsWith("?", StringComparison.Ordinal)) sas = sas[1..];

    // Validate URIs (https only)
    static Uri Https(string v, string name)
    {
        if (!Uri.TryCreate(v, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException($"{name} must be an absolute https:// URI. Got: '{v}'");
        return u;
    }

    var tableUri = Https(tableEndpoint, "TableEndpoint");
    var blobUri  = Https(blobEndpoint,  "BlobEndpoint");
    var queueUri = Https(queueEndpoint, "QueueEndpoint");

    Uri fileUri = !string.IsNullOrEmpty(fileEndpoint)
        ? Https(fileEndpoint!, "FileEndpoint")
        : new Uri($"https://{blobUri.Host.Split('.')[0]}.file.core.windows.net");

    var cred = new AzureSasCredential(sas);

    return (
        new TableServiceClient(tableUri, cred),
        new BlobServiceClient(blobUri, cred),
        new QueueServiceClient(queueUri, cred),
        new ShareServiceClient(fileUri, cred)
    );

    static string? GetPart(string conn, string key)
    {
        foreach (var part in conn.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = part.IndexOf('=');
            if (i <= 0) continue;
            if (part.Substring(0, i).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return part[(i + 1)..].Trim();
        }
        return null;
    }
}
