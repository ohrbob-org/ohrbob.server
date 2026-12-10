using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Ohrbob.Server.Shared.Requests;
using Ohrbob.Web.Configuration;

namespace Ohrbob.Web.Services;

public class RewindApiService : OhrbobApiService
{
    public RewindApiService(
        ILogger<OhrbobApiService> logger,
        IOptions<OhrbobApiOptions> options,
        IHttpClientFactory clientFactory) : base(logger, options, clientFactory)
    {
    }

    public virtual async Task<RewindDto?> GetRewindAsync(string accountId)
    {
        using var request = BuildRequest(HttpMethod.Get, $"/rewind/account/{accountId}");
        using var client = ClientFactory.CreateClient(nameof(OhrbobApiService));
        var response = await client.SendAsync(request);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RewindDto>();
    }
}
