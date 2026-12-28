<%@ WebHandler Language="C#" Class="PublicSite" %>
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Web;

// IIS on the public origin. Do not forward cookies, user headers, redirects or
// query parameters. Only the API's fixed anonymous endpoints can supply markup.
public sealed class PublicSite : IHttpHandler
{
    const string Api = "https://recipes.api.sezginsahin.dk/sites/";
    const string Front = "https://recipes.sezginsahin.dk";
    public bool IsReusable { get { return true; } }

    public void ProcessRequest(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;
        response.TrySkipIisCustomErrors = true;
        response.Cache.SetCacheability(HttpCacheability.NoCache);
        response.Cache.SetNoStore();
        response.ContentEncoding = Encoding.UTF8;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        if (request.HttpMethod != "GET" && request.HttpMethod != "HEAD")
        {
            response.Headers["Allow"] = "GET, HEAD";
            response.StatusCode = 405;
            return;
        }

        string path = request.RawUrl.Split('?')[0];
        string[] parts = path.TrimStart('/').TrimEnd('/').Split('/');
        bool sitemap = path == "/sitemap.xml";
        string endpoint = "sitemap.xml";
        if (!sitemap)
        {
            bool legacy = parts[0] == "profile" && parts.Length == 2;
            bool books = parts.Length >= 2 && parts[1] == "collections" && !legacy;
            string first = Uri.UnescapeDataString(parts[0]);
            if (!legacy && (!first.StartsWith("@") || first.Length < 2 || parts.Length > (books ? 3 : 2)))
            {
                response.StatusCode = 404;
                return;
            }
            string username = legacy ? Uri.UnescapeDataString(parts[1]) : first.Substring(1);
            string slug = !legacy && parts.Length == (books ? 3 : 2)
                ? Uri.UnescapeDataString(parts[parts.Length - 1]) : "";
            if (username.Length == 0 || username.Length > 256 || slug.Length > 120 ||
                (username + slug).IndexOfAny(new char[]{'/', '\\', ';'}) >= 0)
            {
                response.StatusCode = 404;
                return;
            }
            endpoint = "head?username=" + Uri.EscapeDataString(username) +
                "&slug=" + Uri.EscapeDataString(slug) + "&collections=" + (books ? "true" : "false");
        }

        try
        {
            var api = (HttpWebRequest)WebRequest.Create(Api + endpoint);
            api.AllowAutoRedirect = false;
            api.Timeout = api.ReadWriteTimeout = 8000;
            api.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using (var result = (HttpWebResponse)api.GetResponse())
            using (var reader = new StreamReader(result.GetResponseStream(), Encoding.UTF8))
            {
                if (result.StatusCode != HttpStatusCode.OK) { response.StatusCode = 503; return; }
                if (sitemap)
                {
                    response.ContentType = "application/xml";
                    response.Write(reader.ReadToEnd());
                    return;
                }
                string canonical = result.Headers["Content-Location"];
                if (canonical == null || !canonical.StartsWith(Front + "/@", StringComparison.Ordinal) ||
                    !result.ContentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                {
                    response.StatusCode = 503;
                    return;
                }
                if (canonical.Substring(Front.Length) != path)
                {
                    // Temporary only. Revalidate visibility even on historical aliases.
                    response.StatusCode = 302;
                    response.RedirectLocation = canonical.Substring(Front.Length);
                    return;
                }
                string shell = File.ReadAllText(context.Server.MapPath("~/index.html"));
                const string title = "<title>Recipe Hub</title>";
                if (!shell.Contains(title)) { response.StatusCode = 503; return; }
                response.ContentType = "text/html";
                response.Write(shell.Replace(title, reader.ReadToEnd()));
            }
        }
        catch (WebException e)
        {
            using (var result = e.Response as HttpWebResponse)
                response.StatusCode = result != null && result.StatusCode == HttpStatusCode.NotFound ? 404 : 503;
            response.Headers["X-Robots-Tag"] = "noindex";
            response.ContentType = "text/html";
            response.Write("<!doctype html><meta charset=utf-8><title>RecipeHub</title><p>Page unavailable / Siden er ikke tilgængelig</p><a href='/'>RecipeHub</a>");
        }
    }
}
