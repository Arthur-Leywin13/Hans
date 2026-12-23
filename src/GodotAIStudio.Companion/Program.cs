using System.Diagnostics;
using System.Text;
using System.Reflection;
using Microsoft.AspNetCore.Http.Json;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:8765");

var projectRootSetting = Environment.GetEnvironmentVariable("GODOT_PROJECT_ROOT");
var token = Environment.GetEnvironmentVariable("GODOT_AI_TOKEN");
var godotExecutable = Environment.GetEnvironmentVariable("GODOT_EXECUTABLE");

if (string.IsNullOrWhiteSpace(projectRootSetting) || !Directory.Exists(projectRootSetting))
    throw new InvalidOperationException("Set GODOT_PROJECT_ROOT to an existing Godot project folder.");
if (string.IsNullOrWhiteSpace(token) || token.Length < 32)
    throw new InvalidOperationException("Set GODOT_AI_TOKEN to a random secret of at least 32 characters.");

var projectRoot = Path.GetFullPath(projectRootSetting);
var allowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { ".gd", ".tscn", ".tres", ".godot", ".gdshader", ".cs", ".json", ".cfg" };

var uiResource = Assembly.GetExecutingAssembly().GetManifestResourceStream("GodotAIStudio.Companion.LocalUi.html")
    ?? throw new InvalidOperationException("The local UI resource is missing.");
using var uiReader = new StreamReader(uiResource);
var uiHtml = uiReader.ReadToEnd();

var relayUrl = Environment.GetEnvironmentVariable("GODOT_AI_RELAY_URL");
var relayToken = Environment.GetEnvironmentVariable("GODOT_AI_RELAY_TOKEN");
if (!string.IsNullOrWhiteSpace(relayUrl) || !string.IsNullOrWhiteSpace(relayToken))
    builder.Services.AddHostedService<RelayWorker>();

var app = builder.Build();

app.Use(async (context, next) =>
{
    if (context.Request.Path == "/health" || context.Request.Path == "/")
    {
        await next();
        return;
    }

    var supplied = context.Request.Headers.Authorization.ToString();
    if (!supplied.StartsWith("Bearer ", StringComparison.Ordinal) ||
        !CryptographicEquals(supplied[7..], token))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = "Unauthorized" });
        return;
    }
    await next();
});

app.MapGet("/", () => Results.Content(uiHtml, "text/html; charset=utf-8"));

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "Godot AI Studio Companion" }));

app.MapGet("/files", () =>
{
    var entries = Directory.EnumerateFiles(projectRoot, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(projectRoot, path).Replace('\\', '/'))
        .Where(path => allowedExtensions.Contains(Path.GetExtension(path)))
        .Take(2000);
    return Results.Ok(entries);
});

app.MapGet("/file", (string path) =>
{
    var fullPath = ResolveSafePath(path);
    if (fullPath is null || !File.Exists(fullPath)) return Results.NotFound(new { error = "File not found or path not allowed." });
    var info = new FileInfo(fullPath);
    if (info.Length > 1_000_000) return Results.Problem("File exceeds 1 MB limit.", statusCode: 413);
    return Results.Text(File.ReadAllText(fullPath), "text/plain", Encoding.UTF8);
});

app.MapPut("/file", async (FileWriteRequest request) =>
{
    if (string.IsNullOrWhiteSpace(request.Path) || request.Content is null)
        return Results.BadRequest(new { error = "Path and content are required." });
    if (Encoding.UTF8.GetByteCount(request.Content) > 1_000_000)
        return Results.Problem("File exceeds 1 MB limit.", statusCode: 413);

    var fullPath = ResolveSafePath(request.Path);
    if (fullPath is null) return Results.BadRequest(new { error = "Path or extension not allowed." });
    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
    await File.WriteAllTextAsync(fullPath, request.Content, new UTF8Encoding(false));
    return Results.Ok(new { saved = true, path = request.Path });
});

app.MapPost("/validate", async () =>
{
    if (string.IsNullOrWhiteSpace(godotExecutable) || !File.Exists(godotExecutable))
        return Results.BadRequest(new { error = "Set GODOT_EXECUTABLE to the full path of Godot.exe." });

    var start = new ProcessStartInfo
    {
        FileName = godotExecutable,
        WorkingDirectory = projectRoot,
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true
    };
    start.ArgumentList.Add("--headless");
    start.ArgumentList.Add("--path");
    start.ArgumentList.Add(projectRoot);
    start.ArgumentList.Add("--editor");
    start.ArgumentList.Add("--quit");

    using var process = new Process { StartInfo = start };
    process.Start();
    var stdoutTask = process.StandardOutput.ReadToEndAsync();
    var stderrTask = process.StandardError.ReadToEndAsync();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    try { await process.WaitForExitAsync(timeout.Token); }
    catch (OperationCanceledException)
    {
        try { process.Kill(true); } catch { }
        return Results.Problem("Godot validation timed out after 60 seconds.", statusCode: 504);
    }

    var stdout = await stdoutTask;
    var stderr = await stderrTask;
    return Results.Ok(new { exitCode = process.ExitCode, stdout, stderr });
});

app.Run();

string? ResolveSafePath(string relativePath)
{
    if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)) return null;
    var segments = relativePath.Replace('\\', '/').Split('/');
    if (segments.Any(s => s is "" or "." or "..")) return null;
    if (!allowedExtensions.Contains(Path.GetExtension(relativePath))) return null;

    var full = Path.GetFullPath(Path.Combine(projectRoot, relativePath));
    var prefix = projectRoot.EndsWith(Path.DirectorySeparatorChar) ? projectRoot : projectRoot + Path.DirectorySeparatorChar;
    if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;

    var current = projectRoot;
    foreach (var segment in segments)
    {
        current = Path.Combine(current, segment);
        if (File.Exists(current) || Directory.Exists(current))
        {
            var attributes = File.GetAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return null;
        }
    }
    return full;
}

static bool CryptographicEquals(string a, string b)
{
    var aa = Encoding.UTF8.GetBytes(a);
    var bb = Encoding.UTF8.GetBytes(b);
    return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(aa, bb);
}

record FileWriteRequest(string Path, string Content);
