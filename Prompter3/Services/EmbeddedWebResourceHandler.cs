using System.Reflection;
using Microsoft.Web.WebView2.Core;

namespace Teleprompter.Services;

/// <summary>
/// Serves wwwroot's embedded HTML/CSS/JS (see the EmbeddedResource item
/// group in Teleprompter.csproj) directly to WebView2 via
/// WebResourceRequested, entirely bypassing the filesystem. The earlier
/// approach — extracting to a real folder and using
/// SetVirtualHostNameToFolderMapping — hit ERR_ACCESS_DENIED consistently,
/// seemingly because WebView2's sandboxed renderer process couldn't
/// reliably read a plain %LOCALAPPDATA% folder regardless of its ACLs.
/// Streaming straight from the assembly's embedded resource leaves nothing
/// on disk for the renderer to be denied access to.
/// </summary>
public static class EmbeddedWebResourceHandler
{
    private const string ResourcePrefix = "wwwroot/";
    private static readonly Assembly Asm = Assembly.GetExecutingAssembly();

    public static void Attach(CoreWebView2 webView, string hostName)
    {
        webView.AddWebResourceRequestedFilter($"https://{hostName}/*", CoreWebView2WebResourceContext.All);
        webView.WebResourceRequested += (_, e) =>
        {
            var relative = new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
            var stream = Asm.GetManifestResourceStream(ResourcePrefix + relative);
            if (stream == null)
            {
                e.Response = webView.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                return;
            }

            var contentType = Path.GetExtension(relative).ToLowerInvariant() switch
            {
                ".html" => "text/html",
                ".css" => "text/css",
                ".js" => "application/javascript",
                _ => "application/octet-stream",
            };
            // Without this, WebView2's disk cache happily keeps serving a
            // build-old copy of controller.js/display.js across app
            // restarts (there's no Last-Modified/ETag here for it to
            // revalidate against) — every embedded resource is baked fresh
            // into the exe on each build anyway, so caching only risks
            // silently running stale JS instead of ever saving anything.
            e.Response = webView.Environment.CreateWebResourceResponse(
                stream, 200, "OK", $"Content-Type: {contentType}\r\nCache-Control: no-store");
        };
    }
}
