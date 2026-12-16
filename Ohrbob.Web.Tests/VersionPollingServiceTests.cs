using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using Ohrbob.Web.Configuration;
using Ohrbob.Web.Services;

namespace Ohrbob.Web.Tests;

public class VersionPollingServiceTests
{
    private static Mock<HttpMessageHandler> CreateHandler(HttpResponseMessage response)
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(response);
        return handler;
    }

    private static VersionPollingService CreateService(
        HttpMessageHandler apiHandler,
        HttpMessageHandler playerHandler,
        BackendVersionCache cache,
        Mock<ILogger<VersionPollingService>>? logger = null)
    {
        var apiClient = new HttpClient(apiHandler) { BaseAddress = new Uri("https://api.test/") };
        var playerClient = new HttpClient(playerHandler) { BaseAddress = new Uri("https://player.test/") };
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(VersionPollingService.ApiClientName)).Returns(apiClient);
        factory.Setup(f => f.CreateClient(VersionPollingService.PlayerClientName)).Returns(playerClient);
        var options = Options.Create(new OhrbobApiOptions
        {
            BaseUrl = "https://api.test/",
            ApiKey = "key",
            PlayerApiUrl = "https://player.test/"
        });
        logger ??= new Mock<ILogger<VersionPollingService>>();
        return new VersionPollingService(factory.Object, options, cache, logger.Object);
    }

    private static void VerifyLog(
        Mock<ILogger<VersionPollingService>> logger,
        LogLevel level,
        Times times)
    {
        logger.Verify(
            x => x.Log(
                level,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            times);
    }

    private static Mock<HttpMessageHandler> CreateSwitchingHandler(Func<int, HttpResponseMessage> responseForCall)
    {
        var calls = 0;
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => responseForCall(++calls));
        return handler;
    }

    [Test]
    public async Task PollOnce_StoresVersionsAndTags_WhenBothReachable()
    {
        var apiHandler = CreateHandler(new HttpResponseMessage
        {
            StatusCode = HttpStatusCode.OK,
            Content = new StringContent("""{"version":"api-sha","tag":"beta"}""")
        });
        var playerHandler = CreateHandler(new HttpResponseMessage
        {
            StatusCode = HttpStatusCode.OK,
            Content = new StringContent("""{"version":"player-sha","tag":"beta"}""")
        });
        var cache = new BackendVersionCache();
        var service = CreateService(apiHandler.Object, playerHandler.Object, cache);

        await service.PollOnceAsync(CancellationToken.None);

        Assert.That(cache.ApiVersion, Is.EqualTo("api-sha"));
        Assert.That(cache.ApiTag, Is.EqualTo("beta"));
        Assert.That(cache.ApiReachable, Is.True);
        Assert.That(cache.PlayerVersion, Is.EqualTo("player-sha"));
        Assert.That(cache.PlayerTag, Is.EqualTo("beta"));
        Assert.That(cache.PlayerReachable, Is.True);
        Assert.That(cache.LastCheckedUtc, Is.Not.EqualTo(DateTime.MinValue));
    }

    [Test]
    public async Task PollOnce_MarksUnreachable_WhenApiThrows()
    {
        var apiHandler = new Mock<HttpMessageHandler>();
        apiHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("boom"));
        var playerHandler = CreateHandler(new HttpResponseMessage
        {
            StatusCode = HttpStatusCode.OK,
            Content = new StringContent("""{"version":"player-sha","tag":"beta"}""")
        });
        var cache = new BackendVersionCache();
        var service = CreateService(apiHandler.Object, playerHandler.Object, cache);

        await service.PollOnceAsync(CancellationToken.None);

        Assert.That(cache.ApiReachable, Is.False);
        Assert.That(cache.ApiVersion, Is.EqualTo("unknown"));
        Assert.That(cache.PlayerReachable, Is.True);
    }

    [Test]
    public async Task PollOnce_StartupFailure_LogsDebugInsteadOfWarning()
    {
        var apiHandler = new Mock<HttpMessageHandler>();
        apiHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Connection refused"));
        var playerHandler = CreateHandler(new HttpResponseMessage
        {
            StatusCode = HttpStatusCode.OK,
            Content = new StringContent("""{"version":"player-sha","tag":"beta"}""")
        });
        var cache = new BackendVersionCache();
        var logger = new Mock<ILogger<VersionPollingService>>();
        var service = CreateService(apiHandler.Object, playerHandler.Object, cache, logger);

        await service.PollOnceAsync(CancellationToken.None);

        VerifyLog(logger, LogLevel.Warning, Times.Never());
        VerifyLog(logger, LogLevel.Debug, Times.Once());
    }

    [Test]
    public async Task PollOnce_TransitionToUnreachable_LogsWarningOnceAndRecoveryInfo()
    {
        var apiHandler = CreateSwitchingHandler(call => call switch
        {
            1 => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"version":"api-sha","tag":"beta"}""")
            },
            2 => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"version":"api-sha-2","tag":"beta"}""")
            }
        });
        var playerHandler = CreateSwitchingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"version":"player-sha","tag":"beta"}""")
        });
        var cache = new BackendVersionCache();
        var logger = new Mock<ILogger<VersionPollingService>>();
        var service = CreateService(apiHandler.Object, playerHandler.Object, cache, logger);

        await service.PollOnceAsync(CancellationToken.None);
        await service.PollOnceAsync(CancellationToken.None);
        await service.PollOnceAsync(CancellationToken.None);

        VerifyLog(logger, LogLevel.Warning, Times.Once());
        VerifyLog(logger, LogLevel.Information, Times.Once());
        VerifyLog(logger, LogLevel.Error, Times.Never());
    }

    [Test]
    public async Task PollOnce_PersistentFailure_WarnsOnlyAtThreshold()
    {
        var apiHandler = CreateSwitchingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var playerHandler = CreateSwitchingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"version":"player-sha","tag":"beta"}""")
        });
        var cache = new BackendVersionCache();
        var logger = new Mock<ILogger<VersionPollingService>>();
        var service = CreateService(apiHandler.Object, playerHandler.Object, cache, logger);

        for (var i = 0; i < 15; i++)
            await service.PollOnceAsync(CancellationToken.None);

        VerifyLog(logger, LogLevel.Warning, Times.Once());
        VerifyLog(logger, LogLevel.Debug, Times.Exactly(14));
    }
}
