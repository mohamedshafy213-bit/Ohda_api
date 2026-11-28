using System.Text.Json;
using Entities.Models.Databases;
using Entities.Models.Tables;

namespace Service_API.Services;

public interface IOutboxService
{
    Task QueueEventAsync(string eventType, object payload, int branchId);
}

public class OutboxService : IOutboxService
{
    private readonly RepositoryContext _context;

    public OutboxService(RepositoryContext context)
    {
        _context = context;
    }

    public async Task QueueEventAsync(string eventType, object payload, int branchId)
    {
        try
        {
            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = false
            });

            var evt = new OutboxEvent
            {
                EventType = eventType,
                Payload = json,
                PayloadJson = json,
                Status = "Pending",
                BranchId = branchId > 0 ? branchId : (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0 ? _context.CurrentBranchId.Value : 1),
                InsertDate = DateTime.UtcNow
            };

            await _context.OutboxEvents.AddAsync(evt);
            await _context.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[OutboxService Error]: {ex.Message}");
        }
    }
}
