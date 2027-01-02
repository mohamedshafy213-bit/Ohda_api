using Entities.Models.Databases;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;
using Service_API.Services;

namespace Service_API.Helpers;

/// <summary>
/// The one rule for a car's odometer, shared by reservations, walk-ins, job cards and invoices.
/// Vehicle.CurrentMileage is the last recorded reading. A lower reading needs a confirmation, and a confirmed one replaces it.
/// </summary>
public static class VehicleMileage
{
    public const string ConfirmationCode = "LOWER_MILEAGE";

    /// <summary>Records a reading on the car. Returns null when done, or the response asking the user to confirm a lower reading.</summary>
    public static object? Record(Vehicle vehicle, int? reading, bool confirmLower, DateTime now)
    {
        if (reading is not > 0 || reading == vehicle.CurrentMileage) return null;
        if (reading < vehicle.CurrentMileage && !confirmLower)
            return new
            {
                isDone = false,
                code = ConfirmationCode,
                lastMileage = vehicle.CurrentMileage,
                returnMessage = $"تنبيه: قراءة العداد المدخلة ({reading:N0} كم) أقل من آخر قراءة مسجلة للسيارة ({vehicle.CurrentMileage:N0} كم). يرجى التأكيد للمتابعة."
            };
        vehicle.CurrentMileage = reading;
        vehicle.LastUpdate = now;
        return null;
    }

    /// <summary>
    /// Saves a job card's reading and passes it to the car. Call before changing job.Odometer.
    /// An unchanged reading is never questioned, and correcting an older visit never lowers the car's newer reading.
    /// </summary>
    public static async Task<object?> RecordJobAsync(RepositoryContext context, JobCard job, string? plate, int? reading, bool confirmLower, DateTime now)
    {
        if (reading == job.Odometer) return null;
        if (reading > 0 && await FindAsync(context, job.BranchId, job.VehicleId, plate) is { } vehicle)
        {
            var visitDate = job.ClosedDate ?? job.InsertDate;
            var hasNewerVisit = await context.JobCards.AnyAsync(j => j.VehicleId == vehicle.Id && j.Id != job.Id && !j.IsDeleted
                && j.Odometer > 0 && (j.ClosedDate ?? j.InsertDate) > visitDate);
            if (!hasNewerVisit || reading > (vehicle.CurrentMileage ?? 0))
            {
                var confirmation = Record(vehicle, reading, confirmLower, now);
                if (confirmation != null) return confirmation;
            }
            job.VehicleId = vehicle.Id;
        }
        job.Odometer = reading;
        return null;
    }

    /// <summary>Finds the branch's car by id, unless the plate clearly belongs to another car. Spaces and letter forms in the plate do not matter.</summary>
    public static async Task<Vehicle?> FindAsync(RepositoryContext context, int branchId, int? vehicleId, string? plate)
    {
        var byId = vehicleId > 0
            ? await context.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId && v.BranchId == branchId && !v.IsDeleted)
            : null;
        var clean = plate?.Trim() ?? "";
        var normalized = HistoricalCashbookParser.NormalizePlate(clean);
        if (normalized.Length == 0 || (byId != null && HistoricalCashbookParser.NormalizePlate(byId.PlateNumber) == normalized))
            return byId;
        var byPlate = await context.Vehicles.OrderBy(v => v.Id).FirstOrDefaultAsync(v => v.BranchId == branchId && !v.IsDeleted
            && (v.PlateNumber == clean || v.NormalizedPlate == normalized));
        return byPlate ?? byId;
    }

    /// <summary>The reading to show as "last recorded": the car's own value, or its latest visit when the car has none.</summary>
    public static int? Last(Vehicle? vehicle, IEnumerable<JobCard> visitsNewestFirst) =>
        vehicle?.CurrentMileage > 0 ? vehicle.CurrentMileage : visitsNewestFirst.FirstOrDefault(j => j.Odometer > 0)?.Odometer;
}
