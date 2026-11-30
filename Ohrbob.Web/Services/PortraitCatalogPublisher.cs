namespace Ohrbob.Web.Services;

/// <summary>
/// Publishes the discovered portrait catalogue at startup and keeps it fresh for
/// services that start later (the player may boot before the web).
/// </summary>
public class PortraitCatalogPublisher : BackgroundService
{
    // One publish per process is enough; E2E fixtures each build a host.
    private static int _published;

    private readonly PortraitCatalog _catalog;
    private readonly PortraitsApiService _api;
    private readonly ILogger<PortraitCatalogPublisher> _logger;

    public PortraitCatalogPublisher(
        PortraitCatalog catalog,
        PortraitsApiService api,
        ILogger<PortraitCatalogPublisher> logger)
    {
        _catalog = catalog;
        _api = api;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested && Volatile.Read(ref _published) == 0)
        {
            try
            {
                await _api.PublishAsync(_catalog.Portraits);
                Interlocked.Exchange(ref _published, 1);
                _logger.LogInformation("Published {Count} portraits to the API", _catalog.Portraits.Count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not publish the portrait catalogue; retrying in 30 s");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
