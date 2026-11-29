using Entities.Models.Databases;
using Entities.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Service_API.Services;

public class BookingReminderBackgroundWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<BookingReminderBackgroundWorker> _logger;

    public BookingReminderBackgroundWorker(
        IServiceProvider serviceProvider,
        ILogger<BookingReminderBackgroundWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("BookingReminderBackgroundWorker started.");

        try
        {
            // Wait 15 seconds after startup for DB schema synchronization and migrations to complete
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var context = scope.ServiceProvider.GetRequiredService<RepositoryContext>();
                    var whatsApp = scope.ServiceProvider.GetRequiredService<IWhatsAppService>();

                    var now = DateTime.UtcNow;
                    var today = now.Date;
                    var tomorrow = today.AddDays(1);

                    // Find upcoming bookings for today or tomorrow that are confirmed/pending and haven't had a reminder sent
                    var upcomingBookings = await context.Bookings
                        .Where(b => !b.IsDeleted &&
                                    (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Pending) &&
                                    b.ReminderSentAt == null &&
                                    b.BookingDate.Date >= today && b.BookingDate.Date <= tomorrow)
                        .ToListAsync(stoppingToken);

                    foreach (var booking in upcomingBookings)
                    {
                        // Compute scheduled date and time
                        var scheduledDateTime = booking.BookingDate.Date.Add(booking.StartTime);
                        var diffHours = (scheduledDateTime - now).TotalHours;

                        // Send if within 24 hours of booking and not already passed by more than 1 hour
                        if (diffHours <= 24 && diffHours >= -1)
                        {
                            try
                            {
                                await whatsApp.SendBookingReminderAsync(booking.Id, booking.BranchId);
                                _logger.LogInformation("Automatic WhatsApp reminder sent for booking #{BookingNumber} (ID: {Id})", booking.BookingNumber, booking.Id);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogWarning(ex, "Failed to send automatic reminder for booking #{BookingNumber}", booking.BookingNumber);
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error occurred in BookingReminderBackgroundWorker execution loop.");
                }

                // Check every 10 minutes
                await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is shutting down or worker was stopped; exit gracefully
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception in BookingReminderBackgroundWorker.");
        }
        finally
        {
            _logger.LogInformation("BookingReminderBackgroundWorker stopped.");
        }
    }
}
