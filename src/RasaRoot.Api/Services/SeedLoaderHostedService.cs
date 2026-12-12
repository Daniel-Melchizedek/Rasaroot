using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RasaRoot.Data;

namespace RasaRoot.Api.Services;

/// <summary>
/// Runs <see cref="SeedLoader.LoadAsync"/> once at application startup.
/// </summary>
public sealed class SeedLoaderHostedService : IHostedService
{
    private readonly SeedLoader _seedLoader;
    private readonly ILogger<SeedLoaderHostedService> _logger;

    public SeedLoaderHostedService(SeedLoader seedLoader, ILogger<SeedLoaderHostedService> logger)
    {
        _seedLoader = seedLoader;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("SeedLoaderHostedService starting...");
        try
        {
            await _seedLoader.LoadAsync(cancellationToken);
            _logger.LogInformation("SeedLoaderHostedService completed successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SeedLoaderHostedService failed.");
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
