using Microsoft.AspNetCore.WebUtilities;
using System.Net;
using System.Text;

// Optional offline rerun with private, same-day upstream captures. No network fallback.
// Geocoder responses are fixture points in this mode. Live mode uses the real clients.
internal sealed class RecordedFeed(string directory, string source) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var query = QueryHelpers.ParseQuery(request.RequestUri.Query).GetValueOrDefault("q").ToString();
        if (source == "Photon") {
            var name = query.StartsWith("Flakhaven") ? "Flakhaven 2" : "Odense";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = JsonContent.Create(new { features = new[] { new {
                    geometry = new { coordinates = new[] { 10.389, 55.396 } },
                    properties = new { name, postcode = "5000", city = "Odense", countrycode = "DK" }
                } } })
            });
        }
        var file = request.RequestUri.AbsolutePath.EndsWith("/stores") ? "stores.json" :
            (source == "Madpris" ? "mad-" : "atlas-") + query + ".json";
        if (file != Path.GetFileName(file) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        var input = Path.Combine(directory,file);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(File.Exists(input) ? File.ReadAllText(input) :
                source == "Madpris" ? """{"products":[]}""" : """{"ok":true,"data":{"groups":[]}}""",
                Encoding.UTF8, "application/json")
        });
    }
}
