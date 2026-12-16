using System.Text.Json;
using Microsoft.Extensions.Options;
using Ohrbob.Web.Configuration;

namespace Ohrbob.Web.Services;

public class VersionPollingService(
    IHttpClientFactory clientFactory,
    IOptions<OhrbobApiOptions> options,
    BackendVersionCache cache,
    ILogger<VersionPollingService> logger) : BackgroundService
{
    public const string ApiClientName = "version-api";
    public const string PlayerClientName = "version-player";

    // At a 5 s interval this is ~60 s, long enough to cover a normal startup race
    // (including API migrations) without staying silent forever on a real misconfiguration.
    private const int FailureWarningThreshold = 12;

    private readonly ProbeState _apiState = new();
    private readonly ProbeState _playerState = new();

    private sealed class ProbeState
    {
        public bool? Reachable;
        public int ConsecutiveFailures;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            await PollOnceAsync(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await PollOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected when stopping
        }
    }

    public async Task PollOnceAsync(CancellationToken ct)
    {
        var api = await ProbeAsync(ApiClientName, ct);
        var player = await ProbeAsync(PlayerClientName, ct);
        cache.Update(api.Version, api.Tag, api.Reachable, player.Version, player.Tag, player.Reachable, DateTime.UtcNow);
        LogProbeResult("Api", api, _apiState);
        LogProbeResult("Player", player, _playerState);
    }

    private async Task<(string Version, string Tag, bool Reachable, string? Error)> ProbeAsync(string clientName, CancellationToken ct)
    {
        try
        {
            var client = clientFactory.CreateClient(clientName);
            using var response = await client.GetAsync("/health", ct);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            return (root.GetProperty("version").GetString() ?? "unknown",
                    root.TryGetProperty("tag", out var t) ? t.GetString() ?? "" : "",
                    true,
                    null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return ("unknown", "", false, ex.Message);
        }
    }

    private void LogProbeResult(
        string label,
        (string Version, string Tag, bool Reachable, string? Error) result,
        ProbeState state)
    {
        if (result.Reachable)
        {
            if (state.Reachable == false)
                logger.LogInformation("Version probe for {Label} recovered", label);
            state.Reachable = true;
            state.ConsecutiveFailures = 0;
            return;
        }

        state.ConsecutiveFailures++;
        var wasReachable = state.Reachable == true;
        state.Reachable = false;

        if (wasReachable)
            logger.LogWarning("Version probe for {Label} failed: {Error}", label, result.Error);
        else if (state.ConsecutiveFailures == FailureWarningThreshold)
            logger.LogWarning(
                "Version probe for {Label} is still failing after {Attempts} attempts: {Error}",
                label, state.ConsecutiveFailures, result.Error);
        else
            logger.LogDebug("Version probe for {Label} failed: {Error}", label, result.Error);
    }
}
