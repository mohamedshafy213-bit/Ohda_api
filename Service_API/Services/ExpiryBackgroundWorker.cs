using Contracts.Interfaces.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Service_API.Services;

public class ExpiryBackgroundWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ExpiryBackgroundWorker> _logger;

    public ExpiryBackgroundWorker(IServiceProvider serviceProvider, ILogger<ExpiryBackgroundWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("ExpiryBackgroundWorker started.");

        try
        {
            // Catch up immediately on startup (short delay for DB init)
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var writeOff = scope.ServiceProvider.GetRequiredService<ExpiryWriteOffService>();
                    await writeOff.ProcessExpiredBatchesAsync(null, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in ExpiryBackgroundWorker daily run.");
                }

                // Sleep until next check (every 6 hours, plus midnight catch-up is idempotent)
                await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is shutting down or worker was stopped; exit gracefully
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception in ExpiryBackgroundWorker.");
        }
        finally
        {
            _logger.LogInformation("ExpiryBackgroundWorker stopped.");
        }
    }
}
