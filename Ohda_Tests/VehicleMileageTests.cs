using System.Security.Claims;
using System.Text.Json;
using Contracts.DTOs.Client;
using Contracts.DTOs.JobCard;
using Contracts.DTOs.Reservations;
using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Interfaces;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Moq;
using Service_API.Controllers;
using Service_API.Services;

namespace Ohda_Tests;

/// <summary>A mileage reading must reach the vehicle, its history and the next reservation from every screen.</summary>
public class VehicleMileageTests
{
    private static async Task<(RepositoryContext ctx, Vehicle car)> SeedAsync(int? mileage = 50000)
    {
        var options = new DbContextOptionsBuilder<RepositoryContext>()
            .UseInMemoryDatabase("mileage_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        var tenant = new Mock<ICurrentTenant>();
        tenant.Setup(t => t.IsSuperAdmin).Returns(true);
        tenant.Setup(t => t.BranchId).Returns(1);
        var ctx = new RepositoryContext(options, new ConfigurationBuilder().Build(), null, tenant.Object);
        ctx.Branches.Add(new Branch { Id = 1, Name = "فرع", Code = "B1", Currency = "EGP", IsActive = true });
        var client = new Client { BranchId = 1, Name = "أحمد", Phone = "01011111111" };
        ctx.Clients.Add(client);
        ctx.Bays.Add(new Bay { Id = 1, BranchId = 1, Name = "رافعة", IsActive = true });
        await ctx.SaveChangesAsync();
        var car = new Vehicle
        {
            BranchId = 1, ClientId = client.Id, PlateNumber = "أ ب ج 123", NormalizedPlate = HistoricalCashbookParser.NormalizePlate("أ ب ج 123"),
            Brand = "تويوتا", Model = "كورولا", Color = "أحمر", FuelType = "بنزين", CurrentMileage = mileage
        };
        ctx.Vehicles.Add(car);
        await ctx.SaveChangesAsync();
        return (ctx, car);
    }

    private static T As<T>(T controller) where T : ControllerBase
    {
        var identity = new ClaimsIdentity([new(ClaimTypes.Name, "t"), new(ClaimTypes.NameIdentifier, "1"), new(ClaimTypes.Role, "Admin"), new("BranchId", "1"), new("branch_id", "1")], "Test");
        controller.ControllerContext = new() { HttpContext = new DefaultHttpContext { User = new(identity) } };
        controller.HttpContext.Request.Headers["X-Branch-Id"] = "1";
        return controller;
    }

    private static IBranchOperationsService OpenGate() => Mock.Of<IBranchOperationsService>();
    private static BookingsController Bookings(RepositoryContext c) => As(new BookingsController(c, Mock.Of<IOutboxService>(), Mock.Of<IWhatsAppService>(), null, OpenGate()));
    private static JobCardController Jobs(RepositoryContext c) => As(new JobCardController(c, Mock.Of<IInventoryAllocationService>(), Mock.Of<IWhatsAppService>(), null, null, OpenGate()));
    private static ClientsController Clients(RepositoryContext c)
    {
        var clock = new BranchClock(c);
        return As(new ClientsController(c, clock, new AuditTrailService(c, clock)));
    }

    private static JsonElement Body(IActionResult r) =>
        JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static async Task<JobCard> AddJobAsync(RepositoryContext ctx, Vehicle car, int? km, DateTime date, JobCardStatus status = JobCardStatus.Open, int? vehicleId = null, string? plate = null)
    {
        var job = new JobCard
        {
            BranchId = 1, JobNumber = "J" + Guid.NewGuid().ToString("N")[..8], ClientId = car.ClientId, VehicleId = vehicleId ?? car.Id,
            CustomerName = "أحمد", CustomerPhone = "01011111111", CarPlate = plate ?? car.PlateNumber, CarModel = "كورولا", Odometer = km, Status = status, InsertDate = date
        };
        ctx.JobCards.Add(job);
        await ctx.SaveChangesAsync();
        return job;
    }

    private static JobCardUpdateDto Edit(JobCard j, int? km, bool confirm = false) => new()
    {
        CustomerName = j.CustomerName, CustomerPhone = j.CustomerPhone, CarPlate = j.CarPlate, CarModel = j.CarModel, Odometer = km,
        ConfirmLowerMileage = confirm, RevisionReason = "تصحيح العداد", Services = [], Products = []
    };

    private static CreateBookingDto NewBooking(Vehicle car, int? km, bool confirm = false) => new()
    {
        ClientId = car.ClientId, VehicleId = car.Id, NewVehiclePlate = car.PlateNumber, Odometer = km, ConfirmLowerMileage = confirm,
        BayId = 1, BookingDate = DateTime.UtcNow.Date, StartTime = "10:00", AllowOverride = true
    };

    [Fact]
    public async Task WalkIn_KnownCar_SavesReadingOnVehicle()
    {
        var (ctx, car) = await SeedAsync();
        Assert.IsType<OkObjectResult>(await Bookings(ctx).CreateInstantWalkIn(new() { VehicleId = car.Id, CustomerName = "أحمد", CustomerPhone = "01011111111", CarPlate = car.PlateNumber, Odometer = 60000 }));
        Assert.Equal(60000, car.CurrentMileage);
    }

    [Fact]
    public async Task WalkIn_KnownCar_AsksBeforeLowerReading()
    {
        var (ctx, car) = await SeedAsync();
        var r = await Bookings(ctx).CreateInstantWalkIn(new() { VehicleId = car.Id, CustomerName = "أحمد", CustomerPhone = "01011111111", CarPlate = car.PlateNumber, Odometer = 40000 });
        Assert.IsType<BadRequestObjectResult>(r);
        Assert.Equal("LOWER_MILEAGE", Body(r).GetProperty("code").GetString());
        Assert.Equal(50000, Body(r).GetProperty("lastMileage").GetInt32());
        Assert.Empty(ctx.Bookings);
    }

    [Fact]
    public async Task WalkIn_SamePlateDifferentSpacing_DoesNotDuplicateCar()
    {
        var (ctx, car) = await SeedAsync();
        Assert.IsType<OkObjectResult>(await Bookings(ctx).CreateInstantWalkIn(new() { CustomerName = "أحمد", CustomerPhone = "01011111111", CarPlate = "ابج123", Odometer = 60000 }));
        Assert.Equal(1, await ctx.Vehicles.CountAsync());
        Assert.Equal(60000, car.CurrentMileage);
    }

    [Fact]
    public async Task WalkIn_PlateChangedAfterLookup_DoesNotTouchTheFirstCar()
    {
        var (ctx, car) = await SeedAsync();
        Assert.IsType<OkObjectResult>(await Bookings(ctx).CreateInstantWalkIn(new() { VehicleId = car.Id, CustomerName = "أحمد", CustomerPhone = "01011111111", CarPlate = "س ص 999", Odometer = 70000 }));
        Assert.Equal(50000, car.CurrentMileage);
        Assert.Equal(70000, (await ctx.Vehicles.SingleAsync(v => v.Id != car.Id)).CurrentMileage);
    }

    [Fact]
    public async Task Booking_ConfirmedLowerReading_IsReallySaved()
    {
        var (ctx, car) = await SeedAsync();
        Assert.IsType<OkObjectResult>(await Bookings(ctx).Create(NewBooking(car, 40000, confirm: true)));
        Assert.Equal(40000, car.CurrentMileage);
    }

    [Fact]
    public async Task Booking_Reading_FollowsTheCarIntoTheJobCard()
    {
        var (ctx, car) = await SeedAsync();
        Assert.IsType<OkObjectResult>(await Bookings(ctx).Create(NewBooking(car, 61000)));
        var booking = await ctx.Bookings.SingleAsync();
        Assert.IsType<OkObjectResult>(await Bookings(ctx).ConvertToJob(booking.Id));
        Assert.Equal(61000, (await ctx.JobCards.SingleAsync()).Odometer);
    }

    [Fact]
    public async Task Job_UnchangedOldReading_DoesNotBlockTheEdit()
    {
        var (ctx, car) = await SeedAsync();
        var job = await AddJobAsync(ctx, car, 45000, DateTime.UtcNow.AddDays(-3));
        Assert.IsType<OkObjectResult>(await Jobs(ctx).Update(job.Id, Edit(job, 45000)));
        Assert.Equal(50000, car.CurrentMileage);
    }

    [Fact]
    public async Task Job_ConfirmedLowerReading_IsReallySaved()
    {
        var (ctx, car) = await SeedAsync();
        var job = await AddJobAsync(ctx, car, null, DateTime.UtcNow);
        Assert.IsType<BadRequestObjectResult>(await Jobs(ctx).Update(job.Id, Edit(job, 40000)));
        ctx.ChangeTracker.Clear();
        Assert.IsType<OkObjectResult>(await Jobs(ctx).Update(job.Id, Edit(job, 40000, confirm: true)));
        Assert.Equal(40000, (await ctx.Vehicles.SingleAsync()).CurrentMileage);
    }

    [Fact]
    public async Task Job_OlderVisitCorrected_KeepsTheNewerReadingOnTheCar()
    {
        var (ctx, car) = await SeedAsync();
        var older = await AddJobAsync(ctx, car, null, DateTime.UtcNow.AddDays(-30));
        await AddJobAsync(ctx, car, 50000, DateTime.UtcNow);
        Assert.IsType<OkObjectResult>(await Jobs(ctx).Update(older.Id, Edit(older, 30000)));
        Assert.Equal(30000, (await ctx.JobCards.SingleAsync(j => j.Id == older.Id)).Odometer);
        Assert.Equal(50000, car.CurrentMileage);
    }

    [Fact]
    public async Task FinishedJob_OnlyReadingChanged_IsSaved()
    {
        var (ctx, car) = await SeedAsync();
        ctx.Periods.Add(new Period { BranchId = 1, Year = DateTime.UtcNow.Year, Month = DateTime.UtcNow.Month, StartDate = DateTime.UtcNow.Date.AddDays(-5), EndDate = DateTime.UtcNow.Date.AddDays(5), Status = AccountingPeriodStatus.Open });
        var job = await AddJobAsync(ctx, car, null, DateTime.UtcNow, JobCardStatus.Done);
        Assert.IsType<OkObjectResult>(await Jobs(ctx).Update(job.Id, Edit(job, 65000)));
        Assert.Equal(65000, job.Odometer);
        Assert.Equal(65000, car.CurrentMileage);
        Assert.Equal(JobCardStatus.Done, job.Status);
    }

    [Fact]
    public async Task InvoiceCustomerDetails_ReadingReachesTheCar()
    {
        var (ctx, car) = await SeedAsync();
        var job = await AddJobAsync(ctx, car, null, DateTime.UtcNow, JobCardStatus.Paid);
        Assert.IsType<OkObjectResult>(await Jobs(ctx).UpdateCustomerDetails(job.Id, new() { CustomerName = "أحمد", CarPlate = car.PlateNumber, Odometer = 66000, Reason = "تصحيح" }));
        Assert.Equal(66000, car.CurrentMileage);
    }

    [Fact]
    public async Task ClientPage_EditedReading_ShowsInHistoryAndReservationLookup()
    {
        var (ctx, car) = await SeedAsync(500000);
        await AddJobAsync(ctx, car, 500000, DateTime.UtcNow.AddDays(-2)); // typing mistake
        Assert.IsType<OkObjectResult>(await Clients(ctx).UpdateVehicle(car.Id, new() { PlateNumber = car.PlateNumber, Model = car.Model, CurrentMileage = 52000 }));
        Assert.Equal(52000, Body(await Clients(ctx).GetVehicleHistory(car.Id)).GetProperty("singleObject").GetProperty("lastRecordedMileage").GetInt32());
        Assert.Equal(52000, Body(await Clients(ctx).LookupVehicleByPlate(car.PlateNumber)).GetProperty("singleObject").GetProperty("lastOdometer").GetInt32());
    }

    [Fact]
    public async Task ClientPage_EditingReading_KeepsBrandColorAndFuel()
    {
        var (ctx, car) = await SeedAsync();
        await Clients(ctx).UpdateVehicle(car.Id, new() { PlateNumber = car.PlateNumber, Model = car.Model, CurrentMileage = 52000 });
        Assert.Equal(("تويوتا", "أحمر", "بنزين"), (car.Brand, car.Color, car.FuelType));
    }

    [Fact]
    public async Task Lookup_IgnoresReadingsOfTheClientsOtherCars()
    {
        var (ctx, car) = await SeedAsync(null);
        var other = new Vehicle { BranchId = 1, ClientId = car.ClientId, PlateNumber = "س ص 999", NormalizedPlate = HistoricalCashbookParser.NormalizePlate("س ص 999"), Brand = "كيا", Model = "ريو" };
        ctx.Vehicles.Add(other);
        await ctx.SaveChangesAsync();
        await AddJobAsync(ctx, other, 200000, DateTime.UtcNow);
        await AddJobAsync(ctx, car, 30000, DateTime.UtcNow.AddDays(-1));
        var found = Body(await Clients(ctx).LookupVehicleByPlate(car.PlateNumber)).GetProperty("singleObject");
        Assert.Equal(30000, found.GetProperty("lastOdometer").GetInt32());
    }
}
