using Contracts.Interfaces.Services;

namespace Service_API.Services;

public class EgyptSystemClock : ISystemClock
{
    private static readonly TimeZoneInfo CairoTz = ResolveCairoTimeZone();

    private static TimeZoneInfo ResolveCairoTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        }
        catch
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
            }
            catch
            {
                return TimeZoneInfo.CreateCustomTimeZone("Cairo", TimeSpan.FromHours(2), "Egypt Standard Time", "Egypt Standard Time");
            }
        }
    }

    public DateTime UtcNow => DateTime.UtcNow;

    public DateTime CairoNow => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, CairoTz);

    public DateTime CairoToday => CairoNow.Date;
}
