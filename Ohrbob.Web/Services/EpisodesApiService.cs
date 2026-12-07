using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Web.Configuration;

namespace Ohrbob.Web.Services;

public class EpisodesApiService : OhrbobApiService
{
    public EpisodesApiService(
        ILogger<OhrbobApiService> logger,
        IOptions<OhrbobApiOptions> options,
        IHttpClientFactory clientFactory)
        : base(logger, options, clientFactory)
    {
    }

    public virtual async Task<Episode?> GetEpisodeAsync(string episodeId)
    {
        using var request = BuildRequest(HttpMethod.Get, $"/episodes/{Uri.EscapeDataString(episodeId)}");
        using var client = ClientFactory.CreateClient(nameof(OhrbobApiService));
        var response = await client.SendAsync(request);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<Episode>();
    }
}
