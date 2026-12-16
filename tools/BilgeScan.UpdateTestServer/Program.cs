using Microsoft.AspNetCore.StaticFiles;

// Kullanım: BilgeScan.UpdateTestServer --kok <klasör> --port 47811
// Denetim: GET /_kontrol?mod=normal|kapali|kes|bozuk|yavas   Günlük: <kök>\..\sunucu-gunluk.txt
var root = Path.GetFullPath(Arg("--kok") ?? throw new ArgumentException("--kok gerekli"));
var port = int.Parse(Arg("--port") ?? "47811", System.Globalization.CultureInfo.InvariantCulture);
var log = Path.Combine(Path.GetDirectoryName(root)!, "sunucu-gunluk.txt");
var mode = "normal";
var builder = WebApplication.CreateSlimBuilder();
builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
builder.Logging.ClearProviders();
var app = builder.Build();
var types = new FileExtensionContentTypeProvider();

app.MapGet("/_kontrol", (string mod) =>
{
    mode = mod;
    Log($"mod={mod}");
    return Results.Text("mod=" + mod);
});

app.MapGet("/{**path}", async (HttpContext ctx, string path) =>
{
    var full = Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
    Log($"GET /{path} mod={mode} sorgu={ctx.Request.QueryString}");
    if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
    {
        ctx.Response.StatusCode = 404;
        return;
    }

    if (mode == "kapali")
    {
        ctx.Response.StatusCode = 503;
        return;
    }

    var data = await File.ReadAllBytesAsync(full);
    var isPackage = full.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase);
    // Test-only: fail delta requests without failing metadata or full package requests.
    if (mode == "delta-hata" && full.EndsWith("-delta.nupkg", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.StatusCode = 503;
        return;
    }

    if (isPackage && mode == "bozuk")
    {
        data[data.Length / 2] ^= 0xFF;
    }

    ctx.Response.ContentType = types.TryGetContentType(full, out var ct) ? ct : "application/octet-stream";
    ctx.Response.ContentLength = data.Length;
    if (isPackage && mode == "kes")
    {
        await ctx.Response.Body.WriteAsync(data.AsMemory(0, data.Length / 2));
        await ctx.Response.Body.FlushAsync();
        ctx.Abort(); // bağlantı aktarım ortasında kopar / connection drops mid-transfer
        return;
    }

    if (mode == "yavas")
    {
        await Task.Delay(TimeSpan.FromSeconds(40));
    }

    await ctx.Response.Body.WriteAsync(data);
});

Log($"basladi kok={root} port={port}");
app.Run();

string? Arg(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

void Log(string line)
{
    lock (log)
    {
        File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
    }
}
