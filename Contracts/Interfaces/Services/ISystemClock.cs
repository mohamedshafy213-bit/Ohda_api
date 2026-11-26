namespace Contracts.Interfaces.Services;

public interface ISystemClock
{
    DateTime UtcNow { get; }
    DateTime CairoNow { get; }
    DateTime CairoToday { get; }
}
