using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Ohrbob.Web.Configuration;

namespace Ohrbob.Web.Services;

/// <summary>
/// Publishes the discovered portrait catalogue to the API so the player can
/// resolve portrait URLs for devices that never see the web's files.
/// </summary>
public class PortraitsApiService : OhrbobApiService
{
    public PortraitsApiService(
        ILogger<OhrbobApiService> logger,
        IOptions<OhrbobApiOptions> options,
        IHttpClientFactory clientFactory) : base(logger, options, clientFactory)
    {
    }

    public virtual async Task PublishAsync(IReadOnlyList<string> portraits)
    {
        using var request = BuildRequest(HttpMethod.Put, "/portraits");
        request.Content = new StringContent(
            JsonSerializer.Serialize(new { portraits }),
            Encoding.UTF8,
            "application/json");

        using var client = ClientFactory.CreateClient(nameof(OhrbobApiService));
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }
}
