using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeskSlot.Screenshots;

/// <summary>
/// Shows site/ on http://localhost:&lt;port&gt;/ (only this pc), to try it in Edge: Edge does not load captions
/// (WebVTT) from a file:// page. Static files only, with the right types for .vtt and .webm, until Ctrl+C.
/// </summary>
public static class SiteServer
{
    public static async Task<int> RunAsync(string siteDir, int port)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = siteDir, WebRootPath = siteDir, EnvironmentName = "Production" });
        builder.WebHost.UseUrls($"http://localhost:{port}");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var app = builder.Build();
        var files = new PhysicalFileProvider(siteDir);
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".vtt"] = "text/vtt";
        types.Mappings[".webm"] = "video/webm";
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files, ContentTypeProvider = types,
            // Always fresh while trying: a new run of the tool shows at once.
            OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache"
        });
        Console.WriteLine($"De site staat op http://localhost:{port}/ (alleen op deze pc). Stoppen: Ctrl+C.");
        await app.RunAsync();
        return 0;
    }
}
