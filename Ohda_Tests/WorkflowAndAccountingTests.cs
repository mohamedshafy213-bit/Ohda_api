using ClosedXML.Excel;
using Contracts.DTOs.Branch;
using Contracts.DTOs.Damage;
using Contracts.DTOs.Expense;
using Contracts.DTOs.Finance;
using Contracts.DTOs.Inventory;
using Contracts.DTOs.JobCard;
using Contracts.DTOs.Pos;
using Contracts.DTOs.Purchase;
using Contracts.DTOs.Return;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Databases.PostgresDb;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Entities.Models.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Repositories;
using Entities.Models.Interfaces;
using Service_API.Controllers;
using Service_API.Services;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Contracts.DTOs.Closing;
using Xunit;

namespace Ohda_Tests;

public class WorkflowAndAccountingTests
{
    private sealed class TenantFilteredTestContext(
        DbContextOptions options,
        IConfiguration configuration,
        ICurrentTenant tenant)
        : RepositoryContext(options, configuration, null, tenant)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.ApplyGlobalFilters(this);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private class FakeClock : ISystemClock, IBranchClock
    {
        public DateTime UtcNow { get; set; } = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        public DateTime CairoToday => TimeZoneInfo.ConvertTimeFromUtc(UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time")).Date;
        public DateTime CairoNow => TimeZoneInfo.ConvertTimeFromUtc(UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time"));
        public Task<DateTime> GetLocalNowAsync(int branchId, CancellationToken cancellationToken = default) => Task.FromResult(CairoNow);
        public Task<DateTime> GetLocalTodayAsync(int branchId, CancellationToken cancellationToken = default) => Task.FromResult(CairoToday);
        public Task<DateTime> ToLocalAsync(int branchId, DateTime utcDateTime, CancellationToken cancellationToken = default)
            => Task.FromResult(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time")));
        public Task<DateTime> ToUtcAsync(int branchId, DateTime localDateTime, CancellationToken cancellationToken = default)
            => Task.FromResult(localDateTime.Kind == DateTimeKind.Utc
                ? localDateTime
                : TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified), TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time")));
    }

    private static RepositoryContext CreateInMemoryContext(string dbName)
    {
        var opts = new DbContextOptionsBuilder<RepositoryContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var config = new ConfigurationBuilder().Build();
        var tenant = new Mock<ICurrentTenant>();
        tenant.Setup(t => t.IsSuperAdmin).Returns(true);
        tenant.Setup(t => t.BranchId).Returns(1);
        var ctx = new RepositoryContext(opts, config, null, tenant.Object);
        ctx.Database.EnsureCreated();
        return ctx;
    }

    [Fact]
    public void JobCardNumbers_AreUniquePerBranchRatherThanGlobally()
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseInMemoryDatabase(nameof(JobCardNumbers_AreUniquePerBranchRatherThanGlobally))
            .Options;
        var config = new ConfigurationBuilder().Build();
        var tenant = new Mock<ICurrentTenant>();
        tenant.Setup(current => current.IsSuperAdmin).Returns(true);
        tenant.Setup(current => current.BranchId).Returns(1);
        using var ctx = new PostgresContext(options, config, null, tenant.Object);
        var indexes = ctx.Model.FindEntityType(typeof(JobCard))!.GetIndexes();

        Assert.Contains(indexes, index => index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(JobCard.BranchId), nameof(JobCard.JobNumber) }));
        Assert.DoesNotContain(indexes, index => index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(JobCard.JobNumber) }));
    }

    private static void SetUser(ControllerBase controller, int branchId, string role = "Admin", string userName = "tester")
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, userName),
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Role, role),
            new Claim("BranchId", branchId.ToString()),
            new Claim("branch_id", branchId.ToString())
        };
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
        };
        http.Request.Headers["X-Branch-Id"] = branchId.ToString();
        controller.ControllerContext = new ControllerContext { HttpContext = http };
    }

    [Fact]
    public async Task BookingDelete_SoftDeletesWithinBranch()
    {
        using var ctx = CreateInMemoryContext(nameof(BookingDelete_SoftDeletesWithinBranch));
        var booking = new Booking
        {
            Id = 41,
            BranchId = 1,
            BookingNumber = "BK-41",
            ClientId = 1,
            BayId = 1,
            BookingDate = new DateTime(2026, 6, 15),
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(10)
        };
        await ctx.Bookings.AddAsync(booking);
        await ctx.SaveChangesAsync();

        var controller = new BookingsController(ctx, Mock.Of<IOutboxService>(), Mock.Of<IWhatsAppService>());
        SetUser(controller, branchId: 1);

        var result = await controller.Delete(booking.Id, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.True(booking.IsDeleted);
        Assert.NotNull(booking.DeleteDate);
        Assert.Equal("1", booking.DeleteUserCode);
        Assert.False(await ctx.Bookings.AnyAsync(item => item.BranchId == 1 && !item.IsDeleted));
    }

    [Fact]
    public async Task BookingDelete_AllowsReservationLinkedToJobCard()
    {
        using var ctx = CreateInMemoryContext(nameof(BookingDelete_AllowsReservationLinkedToJobCard));
        var booking = new Booking
        {
            Id = 42,
            BranchId = 1,
            BookingNumber = "BK-42",
            ClientId = 1,
            BayId = 1,
            BookingDate = new DateTime(2026, 6, 15),
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(10)
        };
        await ctx.Bookings.AddAsync(booking);
        await ctx.SaveChangesAsync();
        var job = new JobCard
        {
            Id = 900,
            BranchId = 1,
            BookingId = booking.Id,
            JobNumber = "1-900",
            CustomerName = "عميل مرتبط",
            CustomerPhone = "01000000000",
            CarPlate = "ABC900",
            CarModel = "Test"
        };
        await ctx.JobCards.AddAsync(job);
        await ctx.SaveChangesAsync();
        booking.ConvertedJobCardId = job.Id;
        await ctx.SaveChangesAsync();

        var controller = new BookingsController(ctx, Mock.Of<IOutboxService>(), Mock.Of<IWhatsAppService>());
        SetUser(controller, branchId: 1);

        var result = await controller.Delete(booking.Id, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.True(booking.IsDeleted);
        Assert.NotNull(booking.DeleteDate);
        Assert.Equal("1", booking.DeleteUserCode);
        Assert.True(await ctx.JobCards.AnyAsync(item => item.Id == job.Id && !item.IsDeleted));
    }

    [Fact]
    public async Task BookingDelete_CannotDeleteAnotherBranchesReservation()
    {
        using var ctx = CreateInMemoryContext(nameof(BookingDelete_CannotDeleteAnotherBranchesReservation));
        var booking = new Booking
        {
            Id = 43,
            BranchId = 2,
            BookingNumber = "BK-43",
            ClientId = 1,
            BayId = 1,
            BookingDate = new DateTime(2026, 6, 15),
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(10)
        };
        await ctx.Bookings.AddAsync(booking);
        await ctx.SaveChangesAsync();

        var controller = new BookingsController(ctx, Mock.Of<IOutboxService>(), Mock.Of<IWhatsAppService>());
        SetUser(controller, branchId: 1);

        var result = await controller.Delete(booking.Id, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
        Assert.False(booking.IsDeleted);
    }

    [Fact]
    public async Task JobCardList_IncludesJobsWhenLinkedBookingIsSoftDeleted()
    {
        var options = new DbContextOptionsBuilder<RepositoryContext>()
            .UseInMemoryDatabase(nameof(JobCardList_IncludesJobsWhenLinkedBookingIsSoftDeleted))
            .Options;
        var tenant = new Mock<ICurrentTenant>();
        tenant.Setup(item => item.BranchId).Returns(2);
        tenant.Setup(item => item.IsSuperAdmin).Returns(false);
        using var ctx = new TenantFilteredTestContext(options, new ConfigurationBuilder().Build(), tenant.Object);
        ctx.Database.EnsureCreated();

        await ctx.Bookings.AddAsync(new Booking
        {
            Id = 51,
            BranchId = 2,
            BookingNumber = "BK-51",
            ClientId = 1,
            BayId = 1,
            BookingDate = new DateTime(2026, 6, 15),
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(10),
            IsDeleted = true
        });
        await ctx.JobCards.AddAsync(new JobCard
        {
            Id = 51,
            BranchId = 2,
            BookingId = 51,
            JobNumber = "2-2026",
            CustomerName = "عميل اختبار",
            CustomerPhone = "01000000000",
            CarPlate = "ABC123",
            CarModel = "Test"
        });
        await ctx.SaveChangesAsync();

        var controller = new JobCardController(
            ctx,
            Mock.Of<IInventoryAllocationService>(),
            Mock.Of<IWhatsAppService>());
        SetUser(controller, branchId: 2);

        var result = Assert.IsType<OkObjectResult>(await controller.GetAll());
        var response = Assert.IsType<ListOfObjectsResponseModel<JobCardDto>>(result.Value);

        Assert.NotNull(response.Objects);
        var job = Assert.Single(response.Objects);
        Assert.Equal("2-2026", job.JobNumber);
    }

    [Fact]
    public async Task BranchClock_UsesConfiguredTimezoneAndInjectableUtcClock()
    {
        using var ctx = CreateInMemoryContext(nameof(BranchClock_UsesConfiguredTimezoneAndInjectableUtcClock));
        await ctx.Branches.AddAsync(new Branch
        {
            Id = 8,
            Name = "فرع القاهرة",
            Code = "B8",
            Currency = "EGP",
            TimeZone = "Africa/Cairo",
            IsActive = true
        });
        await ctx.SaveChangesAsync();

        var clock = new BranchClock(
            ctx,
            timeProvider: new FixedTimeProvider(new DateTimeOffset(2026, 7, 1, 21, 30, 0, TimeSpan.Zero)));

        Assert.Equal(new DateTime(2026, 7, 2), await clock.GetLocalTodayAsync(8));
        Assert.Equal(
            new DateTime(2026, 7, 1, 21, 0, 0, DateTimeKind.Utc),
            await clock.ToUtcAsync(8, new DateTime(2026, 7, 2, 0, 0, 0)));
    }

    [Fact]
    public async Task BranchOperationsGate_RequiresMonthThenTodayDrawerAndBlocksOvernightDrawer()
    {
        using var ctx = CreateInMemoryContext(nameof(BranchOperationsGate_RequiresMonthThenTodayDrawerAndBlocksOvernightDrawer));
        var today = new DateTime(2026, 6, 15);
        await ctx.Branches.AddAsync(new Branch
        {
            Id = 1,
            Name = "الفرع الرئيسي",
            Code = "MAIN",
            Currency = "EGP",
            TimeZone = "Africa/Cairo",
            IsActive = true
        });
        await ctx.SaveChangesAsync();

        var clock = new FakeClock();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var operations = new BranchOperationsService(ctx, clock, cache);

        Assert.Equal("MONTH_NOT_OPEN", (await operations.CheckPostingGateAsync(1, true))?.Code);

        await ctx.Periods.AddAsync(new Period
        {
            BranchId = 1,
            Year = today.Year,
            Month = today.Month,
            StartDate = new DateTime(today.Year, today.Month, 1),
            EndDate = new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)),
            Status = AccountingPeriodStatus.Open,
            OpenedAt = clock.UtcNow
        });
        await ctx.SaveChangesAsync();
        operations.Invalidate(1);
        Assert.Equal("DRAWER_NOT_OPEN", (await operations.CheckPostingGateAsync(1, true))?.Code);

        await ctx.DailyClosings.AddAsync(new DailyClosing
        {
            BranchId = 1,
            ClosingDate = today.AddDays(-1),
            Status = CashDrawerStatus.Open,
            OpenedAt = clock.UtcNow,
            OpeningBalance = 100
        });
        await ctx.SaveChangesAsync();
        operations.Invalidate(1);
        Assert.Equal("PREVIOUS_DRAWER_OPEN", (await operations.CheckPostingGateAsync(1, true))?.Code);

        var branch = await ctx.Branches.SingleAsync(item => item.Id == 1);
        branch.AllowOvernightShifts = true;
        await ctx.DailyClosings.AddAsync(new DailyClosing
        {
            BranchId = 1,
            ClosingDate = today,
            Status = CashDrawerStatus.Open,
            OpenedAt = clock.UtcNow,
            OpeningBalance = 100
        });
        await ctx.SaveChangesAsync();
        operations.Invalidate(1);
        Assert.Null(await operations.CheckPostingGateAsync(1, true));
    }

    [Fact]
    public async Task BranchOperationsGate_AllowsPostingWhenBackdatedBusinessDayIsOpen()
    {
        using var ctx = CreateInMemoryContext(nameof(BranchOperationsGate_AllowsPostingWhenBackdatedBusinessDayIsOpen));
        var today = new DateTime(2026, 6, 15);
        await ctx.Branches.AddAsync(new Branch
        {
            Id = 1,
            Name = "الفرع الرئيسي",
            Code = "MAIN",
            Currency = "EGP",
            TimeZone = "Africa/Cairo",
            IsActive = true
        });
        await ctx.DailyClosings.AddAsync(new DailyClosing
        {
            BranchId = 1,
            ClosingDate = today.AddDays(-2),
            Status = CashDrawerStatus.Open,
            IsBackdatedWorkingDay = true,
            OpenedAt = new DateTime(2026, 6, 13, 10, 0, 0, DateTimeKind.Utc)
        });
        await ctx.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var operations = new BranchOperationsService(ctx, new FakeClock(), cache);

        Assert.Null(await operations.CheckPostingGateAsync(1, requiresDrawer: true));
        var status = await operations.GetStatusAsync(1);
        Assert.True(status.IsBackdatedActive);
        Assert.Equal(today.AddDays(-2), status.ActiveBusinessDate);
    }

    [Fact]
    public async Task BusinessDateHelper_UsesOpenBackdatedDrawerDateForNewTransactions()
    {
        using var ctx = CreateInMemoryContext(nameof(BusinessDateHelper_UsesOpenBackdatedDrawerDateForNewTransactions));
        var clock = new FakeClock
        {
            UtcNow = new DateTime(2026, 6, 16, 10, 0, 0, DateTimeKind.Utc)
        };
        var businessDate = new DateTime(2026, 6, 13);
        var drawer = new DailyClosing
        {
            BranchId = 1,
            ClosingDate = businessDate,
            Status = CashDrawerStatus.Open,
            IsBackdatedWorkingDay = true,
            OpenedAt = clock.UtcNow
        };
        await ctx.DailyClosings.AddAsync(drawer);
        await ctx.SaveChangesAsync();

        var (effectiveUtc, effectiveLocal, effectiveDate, activeDrawer) =
            await BusinessDateHelper.ResolveActiveBusinessDateAsync(ctx, clock, 1);

        Assert.Equal(businessDate, effectiveDate);
        Assert.Equal(businessDate, effectiveLocal.Date);
        Assert.Equal(drawer.Id, activeDrawer?.Id);
        Assert.NotEqual(clock.UtcNow, effectiveUtc);
    }

    [Fact]
    public async Task DailyDetail_UsesJobBusinessDateInsteadOfRecordCreationTimestamp()
    {
        using var ctx = CreateInMemoryContext(nameof(DailyDetail_UsesJobBusinessDateInsteadOfRecordCreationTimestamp));
        var clock = new FakeClock();
        var businessDay = new DateTime(2026, 6, 13);
        var job = new JobCard
        {
            BranchId = 1,
            BookingId = 1,
            JobNumber = "JOB-BUSINESS-DATE-1",
            CustomerName = "Test client",
            CarPlate = "TEST-1",
            BusinessDate = new DateTime(2026, 6, 13, 10, 0, 0, DateTimeKind.Utc),
            InsertDate = clock.UtcNow,
            TotalAmount = 300m,
            PaidAmount = 100m,
            RemainingBalance = 200m
        };
        await ctx.JobCards.AddAsync(job);
        await ctx.SaveChangesAsync();

        var controller = new FinanceController(ctx, clock);
        SetUser(controller, 1);
        var backdated = await controller.GetDailyDetail(businessDay);
        var today = await controller.GetDailyDetail(clock.CairoToday);

        var backdatedPayload = Assert.IsType<SingleObjectResponseModel<object>>(((OkObjectResult)backdated).Value);
        var todayPayload = Assert.IsType<SingleObjectResponseModel<object>>(((OkObjectResult)today).Value);
        using var backdatedJson = JsonDocument.Parse(JsonSerializer.Serialize(backdatedPayload.SingleObject));
        using var todayJson = JsonDocument.Parse(JsonSerializer.Serialize(todayPayload.SingleObject));
        Assert.Single(backdatedJson.RootElement.GetProperty("jobs").EnumerateArray());
        Assert.Empty(todayJson.RootElement.GetProperty("jobs").EnumerateArray());
    }

    [Fact]
    public async Task MonthPreview_UsesJobBusinessDateInsteadOfRecordCreationTimestamp()
    {
        using var ctx = CreateInMemoryContext(nameof(MonthPreview_UsesJobBusinessDateInsteadOfRecordCreationTimestamp));
        var clock = new FakeClock();
        await ctx.JobCards.AddAsync(new JobCard
        {
            BranchId = 1,
            BookingId = 1,
            JobNumber = "JOB-MONTH-BUSINESS-DATE-1",
            CustomerName = "Test client",
            CarPlate = "TEST-2",
            BusinessDate = new DateTime(2026, 6, 13, 10, 0, 0, DateTimeKind.Utc),
            InsertDate = new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc),
            TotalAmount = 300m,
            PaidAmount = 0m,
            RemainingBalance = 300m
        });
        await ctx.SaveChangesAsync();

        var controller = new MonthClosingController(ctx, clock);
        SetUser(controller, 1);
        var result = await controller.GetMonthClosingPreview(6, 2026);

        var response = Assert.IsType<SingleObjectResponseModel<MonthClosingSummaryDto>>(((OkObjectResult)result).Value);
        Assert.Equal(300m, response.SingleObject!.TotalInvoiced);
        Assert.Equal(300m, response.SingleObject.TotalUnpaid);
    }

    [Fact]
    public async Task FinanceController_ReopensSelectedClosedBusinessDateForPosting()
    {
        using var ctx = CreateInMemoryContext(nameof(FinanceController_ReopensSelectedClosedBusinessDateForPosting));
        var clock = new FakeClock();
        var today = clock.CairoToday;
        var businessDate = today.AddDays(-2);
        await ctx.Branches.AddAsync(new Branch
        {
            Id = 1,
            Name = "الفرع الرئيسي",
            Code = "MAIN",
            Currency = "EGP",
            TimeZone = "Africa/Cairo",
            IsActive = true
        });
        var cashAccount = new FinancialAccount
        {
            BranchId = 1,
            Name = "الخزينة الرئيسية",
            AccountType = FinancialAccountType.CashBox,
            CurrentBalance = 500m,
            IsActive = true
        };
        var bankAccount = new FinancialAccount
        {
            BranchId = 1,
            Name = "الحساب البنكي",
            AccountType = FinancialAccountType.BankAccount,
            IsActive = true
        };
        await ctx.FinancialAccounts.AddAsync(cashAccount);
        await ctx.FinancialAccounts.AddAsync(bankAccount);
        var closedDay = new DailyClosing
        {
            BranchId = 1,
            Account = cashAccount,
            ClosingDate = businessDate,
            Status = CashDrawerStatus.Closed,
            OpeningCash = 250m,
            OpeningVisa = 75m,
            OpeningInstaPay = 25m,
            OpeningBalance = 350m,
            ActualCash = 300m
        };
        await ctx.Periods.AddAsync(new Period
        {
            BranchId = 1,
            Year = businessDate.Year,
            Month = businessDate.Month,
            StartDate = new DateTime(businessDate.Year, businessDate.Month, 1),
            EndDate = new DateTime(businessDate.Year, businessDate.Month,
                DateTime.DaysInMonth(businessDate.Year, businessDate.Month)),
            Status = AccountingPeriodStatus.Open,
            OpenedAt = clock.UtcNow
        });
        await ctx.DailyClosings.AddAsync(closedDay);
        await ctx.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var operations = new BranchOperationsService(ctx, clock, cache);
        var controller = new FinanceController(ctx, clock, operations, new AuditTrailService(ctx, clock));
        SetUser(controller, branchId: 1);

        var result = await controller.OpenCashDrawer(new OpenCashDrawerDto
        {
            BusinessDate = businessDate,
            OpeningCash = 999m,
            OpeningVisa = 999m,
            OpeningInstaPay = 999m,
            ReopenIfClosed = true,
            Notes = "Regression test backdated reopening"
        });

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(CashDrawerStatus.Open, closedDay.Status);
        Assert.True(closedDay.IsBackdatedWorkingDay);
        Assert.Equal(250m, closedDay.OpeningCash);
        Assert.Equal(75m, closedDay.OpeningVisa);
        Assert.Equal(25m, closedDay.OpeningInstaPay);
        Assert.Null(await operations.CheckPostingGateAsync(1, requiresDrawer: true));

        var transferResult = await controller.TransferFunds(new AccountTransferDto
        {
            FromAccountId = cashAccount.Id,
            ToAccountId = bankAccount.Id,
            Amount = 25m,
            TransferDate = today
        });
        Assert.IsType<OkObjectResult>(transferResult);
        var transferTransactions = await ctx.FinancialTransactions.ToListAsync();
        Assert.Equal(2, transferTransactions.Count);
        foreach (var transfer in transferTransactions)
            Assert.Equal(businessDate, (await clock.ToLocalAsync(1, transfer.TransactionDate)).Date);
    }

    [Fact]
    public async Task LegacyPeriodInitialization_DeduplicatesClosingsAndCreatesOnlyOneCurrentPeriod()
    {
        using var ctx = CreateInMemoryContext(nameof(LegacyPeriodInitialization_DeduplicatesClosingsAndCreatesOnlyOneCurrentPeriod));
        await ctx.Branches.AddAsync(new Branch
        {
            Id = 1,
            Name = "الفرع الرئيسي",
            Code = "MAIN",
            Currency = "EGP",
            TimeZone = "Africa/Cairo",
            IsActive = true
        });
        await ctx.MonthClosings.AddRangeAsync(
            new MonthClosing
            {
                BranchId = 1,
                Year = 2026,
                Month = 6,
                ClosedAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc)
            },
            new MonthClosing
            {
                BranchId = 1,
                Year = 2026,
                Month = 6,
                ClosedAt = new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc)
            });
        await ctx.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new BranchOperationsService(ctx, new FakeClock(), cache);

        await service.InitializeLegacyPeriodsAsync();

        var periods = await ctx.Periods.IgnoreQueryFilters()
            .Where(period => period.BranchId == 1)
            .ToListAsync();
        var period = Assert.Single(periods);
        Assert.Equal(2026, period.Year);
        Assert.Equal(6, period.Month);
        Assert.Equal(AccountingPeriodStatus.Open, period.Status);

        await service.InitializeLegacyPeriodsAsync();
        Assert.Single(await ctx.Periods.IgnoreQueryFilters()
            .Where(item => item.BranchId == 1)
            .ToListAsync());
    }

    private static IWebHostEnvironment MockEnv()
    {
        var m = new Mock<IWebHostEnvironment>();
        m.Setup(e => e.WebRootPath).Returns(Path.GetTempPath());
        m.Setup(e => e.ContentRootPath).Returns(Path.GetTempPath());
        return m.Object;
    }

    private static Contracts.interfaces.Repository.IRepositoryWrapper MockRepoWrapper()
    {
        var m = new Mock<Contracts.interfaces.Repository.IRepositoryWrapper>();
        m.Setup(r => r.Products.InvalidateCache());
        m.Setup(r => r.Categories.InvalidateCache());
        m.Setup(r => r.Suppliers.InvalidateCache());
        m.Setup(r => r.Inventories.InvalidateCache());
        return m.Object;
    }

    private static async Task<(Branch branch, Category cat, Supplier sup, FinancialAccount cash, Client client)> SeedBranchAsync(RepositoryContext ctx, int id = 1, decimal initialCash = 10000m)
    {
        var branch = new Branch { Id = id, Name = $"فرع {id}", Code = $"B{id}", Currency = "EGP", IsActive = true, MarginMinPercent = 5, MarginMaxPercent = 200, CostDiffWarnPercent = 30, ExpiryAlertDays = 30, ReturnWindowDays = 14 };
        var cat = new Category { BranchId = id, Name = "زيوت" };
        var sup = new Supplier { BranchId = id, CompanyName = "شركة النيل", Phone = "01000000001" };
        var cash = new FinancialAccount { BranchId = id, Name = "الخزينة الرئيسية", AccountType = FinancialAccountType.CashBox, CurrentBalance = initialCash, IsActive = true };
        var client = new Client { BranchId = id, Name = "أحمد محمد", Phone = "01011111111", CurrentBalance = 0m };
        await ctx.Branches.AddAsync(branch);
        await ctx.Categories.AddAsync(cat);
        await ctx.Suppliers.AddAsync(sup);
        await ctx.FinancialAccounts.AddAsync(cash);
        await ctx.Clients.AddAsync(client);
        await ctx.SaveChangesAsync();
        var clock = new BranchClock(ctx, timeProvider: new FixedTimeProvider(DateTimeOffset.UtcNow));
        var today = await clock.GetLocalTodayAsync(id);
        await ctx.Periods.AddAsync(new Period
        {
            BranchId = id,
            Year = today.Year,
            Month = today.Month,
            StartDate = new DateTime(today.Year, today.Month, 1),
            EndDate = new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)),
            Status = AccountingPeriodStatus.Open,
            OpenedAt = clock.UtcNow
        });
        await ctx.DailyClosings.AddAsync(new DailyClosing
        {
            BranchId = id,
            AccountId = cash.Id,
            ClosingDate = today,
            Status = CashDrawerStatus.Open,
            OpeningBalance = initialCash,
            ExpectedCash = initialCash,
            OpenedAt = clock.UtcNow,
            OpenedByUserName = "tester"
        });
        await ctx.SaveChangesAsync();
        return (branch, cat, sup, cash, client);
    }

    [Fact]
    public async Task JobCard_DoneThenPayment_DeductsStockExactlyOnce()
    {
        using var ctx = CreateInMemoryContext(nameof(JobCard_DoneThenPayment_DeductsStockExactlyOnce));
        var (branch, category, _, _, client) = await SeedBranchAsync(ctx);
        var bay = new Bay { BranchId = branch.Id, Name = "رافعة 1" };
        var product = new Product
        {
            BranchId = branch.Id,
            Name = "فلتر زيت",
            SKU = "FILTER-1",
            CategoryId = category.Id,
            Unit = "قطعة",
            UnitPrice = 100m,
            PurchasePrice = 60m,
            CurrentQuantity = 1m
        };
        var batch = new ProductBatch
        {
            BranchId = branch.Id,
            Product = product,
            BatchCode = "FIFO-1",
            QuantityReceived = 1m,
            QuantityRemaining = 1m,
            CostPerBaseUnit = 60m,
            ReceivedDate = new DateTime(2026, 6, 1)
        };
        await ctx.AddRangeAsync(bay, product, batch);
        await ctx.SaveChangesAsync();

        var booking = new Booking
        {
            BranchId = branch.Id,
            BookingNumber = "B-TEST-1",
            ClientId = client.Id,
            BayId = bay.Id,
            BookingDate = new DateTime(2026, 6, 15),
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(10),
            DurationMinutes = 60,
            Status = BookingStatus.InProgress,
            Source = BookingSource.WalkIn
        };
        var job = new JobCard
        {
            BranchId = branch.Id,
            Booking = booking,
            JobNumber = "J-TEST-1",
            ClientId = client.Id,
            CustomerName = client.Name,
            CustomerPhone = client.Phone,
            CarPlate = "TEST-1",
            CarModel = "Test",
            Status = JobCardStatus.Open,
            TotalAmount = 100m,
            RemainingBalance = 100m,
            Products =
            {
                new JobCardProduct
                {
                    BranchId = branch.Id,
                    ProductId = product.Id,
                    ProductName = product.Name,
                    ProductSKU = product.SKU,
                    Quantity = 1m,
                    UnitPrice = 100m,
                    CostPrice = 60m,
                    TotalPrice = 100m
                }
            }
        };
        await ctx.JobCards.AddAsync(job);
        await ctx.SaveChangesAsync();

        var whatsApp = new Mock<IWhatsAppService>();
        whatsApp.Setup(service => service.NormalizePhone(It.IsAny<string>())).Returns("201011111111");
        whatsApp.Setup(service => service.SendCarReadyNotificationAsync(job.Id, branch.Id))
            .ReturnsAsync(new Contracts.DTOs.WhatsApp.WhatsAppSendResult());
        whatsApp.Setup(service => service.SendInvoiceNotificationAsync(job.Id, branch.Id, It.IsAny<string>()))
            .ReturnsAsync(new Contracts.DTOs.WhatsApp.WhatsAppSendResult());
        var clock = new Mock<IBranchClock>();
        clock.SetupGet(service => service.UtcNow).Returns(new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc));
        var controller = new JobCardController(
            ctx,
            new InventoryAllocationService(ctx, new FakeClock()),
            whatsApp.Object,
            clock.Object);
        SetUser(controller, branch.Id);

        var doneResult = await controller.UpdateStatus(new JobCardStatusUpdateDto { Id = job.Id, Status = JobCardStatus.Done });
        var repeatedDoneResult = await controller.UpdateStatus(new JobCardStatusUpdateDto { Id = job.Id, Status = JobCardStatus.Done });
        var paidWithoutPayment = await controller.UpdateStatus(new JobCardStatusUpdateDto { Id = job.Id, Status = JobCardStatus.Paid });
        var paymentResult = await controller.AddPayment(new JobCardAddPaymentDto
        {
            JobCardId = job.Id,
            Amount = 100m,
            PaymentMethod = PaymentMethod.Cash
        });

        Assert.IsType<OkObjectResult>(doneResult);
        Assert.IsType<OkObjectResult>(repeatedDoneResult);
        Assert.IsType<ConflictObjectResult>(paidWithoutPayment);
        Assert.IsType<OkObjectResult>(paymentResult);
        Assert.Equal(JobCardStatus.Paid, (await ctx.JobCards.SingleAsync(card => card.Id == job.Id)).Status);
        Assert.True((await ctx.JobCards.SingleAsync(card => card.Id == job.Id)).IsStockDeducted);
        Assert.Equal(0m, (await ctx.ProductBatches.SingleAsync(item => item.Id == batch.Id)).QuantityRemaining);
        Assert.Equal(0m, (await ctx.Products.SingleAsync(item => item.Id == product.Id)).CurrentQuantity);
        Assert.Equal(1, await ctx.StockMovements.CountAsync(m =>
            m.DocumentType == "JobCard" && m.DocumentId == job.Id && m.MovementType == StockMovementType.SaleOut));
    }

    [Fact]
    public async Task JobCard_ReopensAndAddsRevisionOnSameInvoiceWithoutRedeductingExistingStock()
    {
        using var ctx = CreateInMemoryContext(nameof(JobCard_ReopensAndAddsRevisionOnSameInvoiceWithoutRedeductingExistingStock));
        var (branch, category, _, _, client) = await SeedBranchAsync(ctx);
        var period = await ctx.Periods.SingleAsync();
        period.Year = 2026;
        period.Month = 6;
        period.StartDate = new DateTime(2026, 6, 1);
        period.EndDate = new DateTime(2026, 6, 30);
        await ctx.DailyClosings.AddAsync(new DailyClosing
        {
            BranchId = branch.Id,
            ClosingDate = new DateTime(2026, 6, 15),
            Status = CashDrawerStatus.Open,
            OpeningBalance = 5000m,
            ExpectedCash = 5000m,
            OpenedAt = new DateTime(2026, 6, 15, 8, 0, 0, DateTimeKind.Utc)
        });
        var bay = new Bay { BranchId = branch.Id, Name = "رافعة التعديل" };
        await ctx.Bays.AddAsync(bay);
        await ctx.SaveChangesAsync();
        var booking = new Booking
        {
            BranchId = branch.Id,
            BookingNumber = "B-REVISION-1",
            ClientId = client.Id,
            BayId = bay.Id,
            BookingDate = new DateTime(2026, 6, 15),
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(10),
            DurationMinutes = 60,
            Status = BookingStatus.InProgress,
            Source = BookingSource.WalkIn
        };
        await ctx.Bookings.AddAsync(booking);
        await ctx.SaveChangesAsync();

        var product = new Product
        {
            BranchId = branch.Id,
            Name = "قطعة التعديل",
            SKU = "REV-PART",
            CategoryId = category.Id,
            Unit = "قطعة",
            UnitPrice = 100m,
            PurchasePrice = 60m,
            CurrentQuantity = 4m
        };
        var batch = new ProductBatch
        {
            BranchId = branch.Id,
            Product = product,
            BatchCode = "REV-FIFO-1",
            QuantityReceived = 5m,
            QuantityRemaining = 4m,
            CostPerBaseUnit = 60m,
            ReceivedDate = new DateTime(2026, 6, 1)
        };
        await ctx.AddRangeAsync(product, batch);
        await ctx.SaveChangesAsync();

        var job = new JobCard
        {
            BranchId = branch.Id,
            BookingId = booking.Id,
            Booking = booking,
            JobNumber = "J-REVISION-1",
            ClientId = client.Id,
            CustomerName = client.Name,
            CustomerPhone = client.Phone,
            CarPlate = "TEST-REV",
            CarModel = "Test",
            Status = JobCardStatus.Paid,
            SubTotal = 200m,
            TotalAmount = 200m,
            PaidAmount = 200m,
            RemainingBalance = 0m,
            IsStockDeducted = true,
            InsertDate = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc),
            ClosedDate = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc),
            Services =
            {
                new JobCardService
                {
                    BranchId = branch.Id,
                    ServiceName = "فحص",
                    Category = "ميكانيكا",
                    Price = 100m
                }
            },
            Products =
            {
                new JobCardProduct
                {
                    BranchId = branch.Id,
                    ProductId = product.Id,
                    ProductName = product.Name,
                    ProductSKU = product.SKU,
                    Unit = product.Unit,
                    Quantity = 1m,
                    UnitPrice = 100m,
                    CostPrice = 60m,
                    TotalPrice = 100m
                }
            }
        };
        await ctx.JobCards.AddAsync(job);
        await ctx.SaveChangesAsync();
        await ctx.StockMovements.AddAsync(new StockMovement
        {
            BranchId = branch.Id,
            ProductId = product.Id,
            BatchId = batch.Id,
            DocumentType = "JobCard",
            DocumentId = job.Id,
            MovementType = StockMovementType.SaleOut,
            Quantity = 1m,
            QuantityBefore = 5m,
            QuantityAfter = 4m,
            CostPrice = 60m,
            UnitPrice = 100m,
            MovementDate = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc)
        });
        await ctx.SaveChangesAsync();

        var clock = new FakeClock { UtcNow = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc) };
        var controller = new JobCardController(
            ctx,
            new InventoryAllocationService(ctx, clock),
            new Mock<IWhatsAppService>().Object,
            clock);
        SetUser(controller, branch.Id, "Manager");

        var reopenResult = await controller.UpdateStatus(new JobCardStatusUpdateDto
        {
            Id = job.Id,
            Status = JobCardStatus.Open,
            Reason = "عودة السيارة لنفس العطل"
        });
        var revisionResult = await controller.Update(job.Id, new JobCardUpdateDto
        {
            Id = job.Id,
            CustomerName = job.CustomerName,
            CustomerPhone = job.CustomerPhone,
            CarPlate = job.CarPlate,
            CarModel = job.CarModel,
            Discount = 0m,
            Tax = 0m,
            RevisionReason = "إضافة خدمة بعد عودة السيارة",
            Services =
            [
                new JobCardServiceItemDto
                {
                    ServiceName = "فحص",
                    Category = "ميكانيكا",
                    Price = 150m
                },
                new JobCardServiceItemDto
                {
                    ServiceName = "إصلاح إضافي",
                    Category = "ميكانيكا",
                    Price = 200m
                }
            ],
            Products =
            [
                new JobCardProductItemDto
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    Unit = product.Unit,
                    Quantity = 2m,
                    UnitPrice = 100m
                }
            ]
        });

        Assert.IsType<OkObjectResult>(reopenResult);
        Assert.IsType<OkObjectResult>(revisionResult);
        var revisedJob = await ctx.JobCards
            .Include(card => card.Services)
            .SingleAsync(card => card.Id == job.Id);
        Assert.Equal("J-REVISION-1", revisedJob.JobNumber);
        Assert.Equal(JobCardStatus.Done, revisedJob.Status);
        Assert.True(revisedJob.IsStockDeducted);
        Assert.Equal(550m, revisedJob.TotalAmount);
        Assert.Equal(200m, revisedJob.PaidAmount);
        Assert.Equal(350m, revisedJob.RemainingBalance);
        Assert.Equal(3, revisedJob.Services.Count(service => !service.IsDeleted));
        Assert.Equal(2m, revisedJob.Products.Where(item => !item.IsDeleted).Sum(item => item.Quantity));
        Assert.Equal(3m, (await ctx.ProductBatches.SingleAsync(item => item.Id == batch.Id)).QuantityRemaining);
        Assert.Equal(3m, (await ctx.Products.SingleAsync(item => item.Id == product.Id)).CurrentQuantity);
        Assert.Equal(BookingStatus.Completed, (await ctx.Bookings.SingleAsync(item => item.Id == booking.Id)).Status);
        Assert.Equal(2, await ctx.StockMovements.CountAsync(m =>
            m.DocumentType == "JobCard" && m.DocumentId == job.Id && m.MovementType == StockMovementType.SaleOut));
        Assert.Contains(await ctx.PlatformAuditLogs.ToListAsync(), entry => entry.Action == "JobCard.Revised");

        var paymentResult = await controller.AddPayment(new JobCardAddPaymentDto
        {
            JobCardId = job.Id,
            Amount = 350m,
            PaymentMethod = PaymentMethod.Cash,
            Notes = "سداد فرق تعديل الفاتورة"
        });
        Assert.IsType<OkObjectResult>(paymentResult);
        revisedJob = await ctx.JobCards.SingleAsync(card => card.Id == job.Id);
        Assert.Equal(JobCardStatus.Paid, revisedJob.Status);
        Assert.Equal(550m, revisedJob.PaidAmount);
        Assert.Equal(0m, revisedJob.RemainingBalance);
    }

    [Fact]
    public async Task JobCard_CustomerDetailsEdit_RequiresReasonAndWritesAudit()
    {
        using var ctx = CreateInMemoryContext(nameof(JobCard_CustomerDetailsEdit_RequiresReasonAndWritesAudit));
        var (branch, _, _, _, client) = await SeedBranchAsync(ctx);
        var bay = new Bay { BranchId = branch.Id, Name = "رافعة اختبار" };
        await ctx.Bays.AddAsync(bay);
        await ctx.SaveChangesAsync();

        var booking = new Booking
        {
            BranchId = branch.Id,
            BookingNumber = "B-CUSTOMER-EDIT",
            ClientId = client.Id,
            BayId = bay.Id,
            BookingDate = new DateTime(2026, 6, 15),
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(10),
            DurationMinutes = 60,
            Status = BookingStatus.InProgress,
            Source = BookingSource.WalkIn
        };
        var job = new JobCard
        {
            BranchId = branch.Id,
            Booking = booking,
            JobNumber = "J-CUSTOMER-EDIT",
            ClientId = client.Id,
            CustomerName = client.Name,
            CustomerPhone = client.Phone,
            CarPlate = "OLD-PLATE",
            CarModel = "Old model"
        };
        await ctx.JobCards.AddAsync(job);
        await ctx.SaveChangesAsync();

        var clock = new Mock<IBranchClock>();
        clock.SetupGet(service => service.UtcNow).Returns(new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc));
        var controller = new JobCardController(
            ctx,
            new InventoryAllocationService(ctx, new FakeClock()),
            new Mock<IWhatsAppService>().Object,
            clock.Object);
        SetUser(controller, branch.Id);

        var missingReason = await controller.UpdateCustomerDetails(job.Id, new JobCardCustomerDetailsUpdateDto
        {
            CustomerName = "عميل بعد التصحيح",
            CarPlate = "NEW-PLATE"
        });
        Assert.IsType<BadRequestObjectResult>(missingReason);

        var result = await controller.UpdateCustomerDetails(job.Id, new JobCardCustomerDetailsUpdateDto
        {
            CustomerName = "عميل بعد التصحيح",
            CustomerPhone = "01011112222",
            CarPlate = "NEW-PLATE",
            CarModel = "Updated model",
            Odometer = 50000,
            Reason = "تصحيح بيانات العميل"
        });

        Assert.IsType<OkObjectResult>(result);
        var savedJob = await ctx.JobCards.SingleAsync(card => card.Id == job.Id);
        Assert.Equal("عميل بعد التصحيح", savedJob.CustomerName);
        Assert.Equal("NEW-PLATE", savedJob.CarPlate);
        var audit = await ctx.PlatformAuditLogs.SingleAsync();
        Assert.Equal("JobCard.CustomerDetailsEdited", audit.Action);
        Assert.Equal("تصحيح بيانات العميل", audit.Reason);
        Assert.Contains("OLD-PLATE", audit.Details);
        Assert.Contains("NEW-PLATE", audit.Details);
    }

    [Fact]
    public async Task HistoricalInvoiceImport_RequiresDateAndRejectsOverwrite()
    {
        using var ctx = CreateInMemoryContext(nameof(HistoricalInvoiceImport_RequiresDateAndRejectsOverwrite));
        await SeedBranchAsync(ctx);
        var controller = new UniversalImportController(ctx, MockRepoWrapper());
        SetUser(controller, 1);

        var result = await controller.CommitHistoricalInvoices(new UniversalImportController.HistoricalCommitRequestDto
        {
            Items =
            {
                new HistoricalStagingItem
                {
                    LineType = HistoricalLineType.Invoice,
                    InvoiceNumber = "OLD-2020-1",
                    ClientName = "عميل أرشيف",
                    CarPlate = "OLD-PLATE",
                    Amount = 500m
                }
            }
        });

        Assert.IsType<BadRequestObjectResult>(result);

        var historicalDate = new DateTime(2020, 3, 2);
        var importResult = await controller.CommitHistoricalInvoices(new UniversalImportController.HistoricalCommitRequestDto
        {
            Items =
            {
                new HistoricalStagingItem
                {
                    LineType = HistoricalLineType.Invoice,
                    InvoiceNumber = "OLD-2020-1",
                    Date = historicalDate,
                    ClientName = "عميل أرشيف",
                    CarPlate = "OLD-PLATE",
                    Amount = 500m
                }
            }
        });
        Assert.IsType<OkObjectResult>(importResult);

        var importedJob = await ctx.JobCards.SingleAsync(card => card.JobNumber == "OLD-2020-1");
        Assert.Equal(historicalDate.Date, importedJob.InsertDate?.Date);
        Assert.Equal(historicalDate.Date, importedJob.ClosedDate?.Date);

        var overwriteResult = await controller.CommitHistoricalInvoices(new UniversalImportController.HistoricalCommitRequestDto
        {
            DuplicateStrategy = "update",
            Items =
            {
                new HistoricalStagingItem
                {
                    LineType = HistoricalLineType.Invoice,
                    InvoiceNumber = "OLD-2020-1",
                    Date = new DateTime(2020, 3, 2),
                    ClientName = "عميل أرشيف",
                    CarPlate = "OLD-PLATE",
                    Amount = 500m
                }
            }
        });

        Assert.IsType<BadRequestObjectResult>(overwriteResult);
        Assert.Equal(1, await ctx.JobCards.CountAsync());
    }

    [Fact]
    public async Task Purchase_Packaging_BoxOf24At960_Creates48BaseUnitsAtCost40()
    {
        using var ctx = CreateInMemoryContext(nameof(Purchase_Packaging_BoxOf24At960_Creates48BaseUnitsAtCost40));
        var (_, cat, sup, cash, _) = await SeedBranchAsync(ctx);
        var prod = new Product { BranchId = 1, Name = "زيت توتال", SKU = "P-000001", Barcode = "111", CategoryId = cat.Id, Unit = "زجاجة", UnitPrice = 60m, PurchasePrice = 40m, CurrentQuantity = 0m };
        await ctx.Products.AddAsync(prod);
        await ctx.SaveChangesAsync();

        var ctrl = new PurchasesController(ctx, MockEnv(), MockRepoWrapper());
        SetUser(ctrl, 1);

        var res = await ctrl.Create(new PurchaseCreateDto
        {
            SupplierId = sup.Id,
            PaymentType = PurchasePaymentType.PaidNow,
            PaidAmount = 1920m,
            FinancialAccountId = cash.Id,
            Items = new()
            {
                new PurchaseItemCreateDto
                {
                    ProductId = prod.Id,
                    PurchaseUnitName = "كرتونة",
                    PackageMultiplier = 24m,
                    Quantity = 2m,
                    UnitCost = 960m
                }
            }
        }) as OkObjectResult;

        Assert.NotNull(res);
        var updatedProd = await ctx.Products.FirstAsync(p => p.Id == prod.Id);
        Assert.Equal(48m, updatedProd.CurrentQuantity);
        Assert.Equal(40m, updatedProd.PurchasePrice);

        var batch = await ctx.ProductBatches.FirstAsync(b => b.ProductId == prod.Id);
        Assert.Equal(48m, batch.QuantityRemaining);
        Assert.Equal(40m, batch.CostPerBaseUnit);
    }

    [Fact]
    public async Task SerialTracking_BlocksDuplicates_BlocksUnserializedSale_AndSellsExactSerial()
    {
        using var ctx = CreateInMemoryContext(nameof(SerialTracking_BlocksDuplicates_BlocksUnserializedSale_AndSellsExactSerial));
        var (_, cat, sup, cash, _) = await SeedBranchAsync(ctx);
        var prod = new Product { BranchId = 1, Name = "بطارية بوش", SKU = "P-000010", CategoryId = cat.Id, Unit = "قطعة", UnitPrice = 2000m, TrackSerialNumbers = true };
        await ctx.Products.AddAsync(prod);
        await ctx.SaveChangesAsync();

        var purCtrl = new PurchasesController(ctx, MockEnv(), MockRepoWrapper());
        SetUser(purCtrl, 1);

        // Duplicate serial in same purchase
        var dupRes = await purCtrl.Create(new PurchaseCreateDto
        {
            SupplierId = sup.Id,
            PaidAmount = 3000m,
            FinancialAccountId = cash.Id,
            Items = new()
            {
                new PurchaseItemCreateDto { ProductId = prod.Id, Quantity = 2, UnitCost = 1500m, SerialNumbers = new() { "SN-100", "SN-100" } }
            }
        });
        Assert.IsType<BadRequestObjectResult>(dupRes);

        // Valid purchase with 2 distinct serials
        var okPur = await purCtrl.Create(new PurchaseCreateDto
        {
            SupplierId = sup.Id,
            PaidAmount = 3000m,
            FinancialAccountId = cash.Id,
            Items = new()
            {
                new PurchaseItemCreateDto { ProductId = prod.Id, Quantity = 2, UnitCost = 1500m, SerialNumbers = new() { "SN-100", "SN-200" } }
            }
        });
        Assert.IsType<OkObjectResult>(okPur);

        // POS sale without serial must fail
        var alloc = new InventoryAllocationService(ctx, new FakeClock());
        var posCtrl = new PosController(ctx, alloc);
        SetUser(posCtrl, 1);

        var failSale = await posCtrl.CreateSale(new PosSaleCreateDto
        {
            FinancialAccountId = cash.Id,
            PaymentMethod = PaymentMethod.Cash,
            Items = new() { new PosSaleItemDto { ProductId = prod.Id, Quantity = 1, UnitPrice = 2000m } }
        });
        Assert.IsType<BadRequestObjectResult>(failSale);

        // POS sale with exact serial succeeds
        var okSale = await posCtrl.CreateSale(new PosSaleCreateDto
        {
            FinancialAccountId = cash.Id,
            PaymentMethod = PaymentMethod.Cash,
            Items = new() { new PosSaleItemDto { ProductId = prod.Id, Quantity = 1, UnitPrice = 2000m, SerialNumbers = new() { "SN-200" } } }
        });
        Assert.IsType<OkObjectResult>(okSale);

        var sn200 = await ctx.ProductItems.FirstAsync(i => i.SerialNumber == "SN-200");
        Assert.Equal(ProductItemStatus.Exited, sn200.Status);
        var sn100 = await ctx.ProductItems.FirstAsync(i => i.SerialNumber == "SN-100");
        Assert.Equal(ProductItemStatus.InStock, sn100.Status);
    }

    [Fact]
    public async Task CustomerReturn_JobCard_PartialProductAndService_And_UnpaidBalanceSplit()
    {
        using var ctx = CreateInMemoryContext(nameof(CustomerReturn_JobCard_PartialProductAndService_And_UnpaidBalanceSplit));
        var (_, cat, sup, cash, client) = await SeedBranchAsync(ctx, 1, 5000m);
        var clock = new FakeClock();
        var prod = new Product { BranchId = 1, Name = "تيل فرامل", SKU = "P-000001", CategoryId = cat.Id, Unit = "طقم", UnitPrice = 500m, PurchasePrice = 300m, CurrentQuantity = 0m };
        await ctx.Products.AddAsync(prod);
        await ctx.SaveChangesAsync();

        var purCtrl = new PurchasesController(ctx, MockEnv(), MockRepoWrapper());
        SetUser(purCtrl, 1);
        await purCtrl.Create(new PurchaseCreateDto
        {
            SupplierId = sup.Id,
            PaidAmount = 600m,
            FinancialAccountId = cash.Id,
            Items = new() { new PurchaseItemCreateDto { ProductId = prod.Id, Quantity = 2, UnitCost = 300m } }
        });

        // Create JobCard: 200 service + 2 items @ 500 = 1200 total, 800 paid, 400 unpaid
        var jc = new JobCard
        {
            BranchId = 1,
            JobNumber = "JOB-2606-0001",
            ClientId = client.Id,
            CustomerName = client.Name,
            CarPlate = "أ ب 123",
            SubTotal = 1200m,
            TotalAmount = 1200m,
            PaidAmount = 800m,
            RemainingBalance = 400m,
            IsStockDeducted = true,
            Status = JobCardStatus.Done
        };
        await ctx.JobCards.AddAsync(jc);
        client.CurrentBalance = 400m;
        await ctx.SaveChangesAsync();

        var alloc = new InventoryAllocationService(ctx, clock);
        var allocRes = await alloc.AllocateAndDeductSaleAsync(1, new() { new SalePostingItemRequest { ProductId = prod.Id, Quantity = 2 } }, "JobCard", jc.Id, jc.JobNumber, client.Name, "tester");
        Assert.True(allocRes.Success);

        var jcProd = new JobCardProduct { BranchId = 1, JobCardId = jc.Id, ProductId = prod.Id, ProductName = prod.Name, Quantity = 2, UnitPrice = 500m, CostPrice = 300m, TotalPrice = 1000m };
        var jcSvc = new JobCardService { BranchId = 1, JobCardId = jc.Id, ServiceName = "تركيب تيل", Price = 200m };
        await ctx.JobCardProducts.AddAsync(jcProd);
        await ctx.JobCardServices.AddAsync(jcSvc);
        await ctx.SaveChangesAsync();

        // Return 1 product (500, restocked) + 100 service = 600 total -> 400 clears unpaid debt, 200 cash refund
        var retCtrl = new ReturnsController(ctx, alloc, clock, MockRepoWrapper());
        SetUser(retCtrl, 1);

        var rawRetRes = await retCtrl.Create(new ProductReturnCreateDto
        {
            ReturnType = ProductReturnType.ClientReturn,
            OriginalJobCardId = jc.Id,
            RefundMethod = RefundMethod.CashRefund,
            FinancialAccountId = cash.Id,
            Items = new()
            {
                new ProductReturnItemCreateDto { LineType = ReturnLineType.Product, JobCardProductId = jcProd.Id, ProductId = prod.Id, Quantity = 1, UnitPrice = 500m, RestockToInventory = true },
                new ProductReturnItemCreateDto { LineType = ReturnLineType.Service, JobCardServiceId = jcSvc.Id, Quantity = 1, UnitPrice = 100m, ReturnAmountOverride = 100m, Description = "تركيب تيل" }
            }
        });
        Assert.True(rawRetRes is OkObjectResult, ((rawRetRes as ObjectResult)?.Value as SingleObjectResponseModel)?.ReturnMessage ?? rawRetRes.GetType().Name);
        var retRes = (OkObjectResult)rawRetRes;
        var dto = ((SingleObjectResponseModel<ProductReturnDto>)retRes!.Value!).SingleObject!;
        Assert.Equal(600m, dto.TotalAmount);
        Assert.Equal(400m, dto.UnpaidBalanceApplied);
        Assert.Equal(200m, dto.CashOrBalanceRefunded);

        var dbClient = await ctx.Clients.FirstAsync(c => c.Id == client.Id);
        Assert.Equal(0m, dbClient.CurrentBalance);

        var dbProd = await ctx.Products.FirstAsync(p => p.Id == prod.Id);
        Assert.Equal(1m, dbProd.CurrentQuantity); // Restocked +1

        // Try returning 2 more products (exceeds 2-1 = 1 remaining) -> must reject
        var exceedRes = await retCtrl.Create(new ProductReturnCreateDto
        {
            ReturnType = ProductReturnType.ClientReturn,
            OriginalJobCardId = jc.Id,
            RefundMethod = RefundMethod.AccountBalance,
            Items = new() { new ProductReturnItemCreateDto { LineType = ReturnLineType.Product, JobCardProductId = jcProd.Id, ProductId = prod.Id, Quantity = 2, UnitPrice = 500m, RestockToInventory = true } }
        });
        Assert.IsType<BadRequestObjectResult>(exceedRes);
    }

    [Fact]
    public async Task CustomerReturn_1000Total_400Paid_700Return_Cancels600Debt_Refunds100Cash()
    {
        using var ctx = CreateInMemoryContext(nameof(CustomerReturn_1000Total_400Paid_700Return_Cancels600Debt_Refunds100Cash));
        var (_, cat, sup, cash, client) = await SeedBranchAsync(ctx, 1, 5000m);
        var clock = new FakeClock();
        var prod = new Product { BranchId = 1, Name = "فلتر", SKU = "P-000001", CategoryId = cat.Id, Unit = "قطعة", UnitPrice = 1000m, PurchasePrice = 600m, CurrentQuantity = 0m };
        await ctx.Products.AddAsync(prod);
        await ctx.SaveChangesAsync();

        var purCtrl = new PurchasesController(ctx, MockEnv(), MockRepoWrapper());
        SetUser(purCtrl, 1);
        await purCtrl.Create(new PurchaseCreateDto { SupplierId = sup.Id, PaidAmount = 600m, FinancialAccountId = cash.Id, Items = new() { new PurchaseItemCreateDto { ProductId = prod.Id, Quantity = 1, UnitCost = 600m } } });

        var alloc = new InventoryAllocationService(ctx, clock);
        var posInv = new PosInvoice { BranchId = 1, InvoiceNumber = "POS-001", ClientId = client.Id, TotalAmount = 1000m, NetAmount = 1000m, PaidAmount = 400m, PaymentMethod = PaymentMethod.Other };
        await ctx.PosInvoices.AddAsync(posInv);
        client.CurrentBalance = 600m;
        await ctx.SaveChangesAsync();

        await alloc.AllocateAndDeductSaleAsync(1, new() { new SalePostingItemRequest { ProductId = prod.Id, Quantity = 1 } }, "POS", posInv.Id, posInv.InvoiceNumber, client.Name, "tester");
        var posItem = new PosInvoiceItem { BranchId = 1, PosInvoiceId = posInv.Id, ProductId = prod.Id, Quantity = 1, BaseQuantity = 1, UnitPrice = 1000m, CostPrice = 600m, TotalPrice = 1000m };
        await ctx.PosInvoiceItems.AddAsync(posItem);
        await ctx.SaveChangesAsync();

        var retCtrl = new ReturnsController(ctx, alloc, clock, MockRepoWrapper());
        SetUser(retCtrl, 1);
        var rawRes = await retCtrl.Create(new ProductReturnCreateDto
        {
            ReturnType = ProductReturnType.ClientReturn,
            OriginalPosInvoiceId = posInv.Id,
            RefundMethod = RefundMethod.CashRefund,
            FinancialAccountId = cash.Id,
            Items = new() { new ProductReturnItemCreateDto { LineType = ReturnLineType.Product, PosInvoiceItemId = posItem.Id, ProductId = prod.Id, Quantity = 1, UnitPrice = 700m, ReturnAmountOverride = 700m, RestockToInventory = false } }
        });
        Assert.True(rawRes is OkObjectResult, ((rawRes as ObjectResult)?.Value as SingleObjectResponseModel)?.ReturnMessage ?? rawRes.GetType().Name);
        var res = (OkObjectResult)rawRes;
        var dto = ((SingleObjectResponseModel<ProductReturnDto>)res!.Value!).SingleObject!;
        Assert.Equal(600m, dto.UnpaidBalanceApplied);
        Assert.Equal(100m, dto.CashOrBalanceRefunded);
        Assert.Equal(0m, (await ctx.Clients.FirstAsync(c => c.Id == client.Id)).CurrentBalance);
    }

    [Fact]
    public async Task ClosedMonthReturn_PostsInCurrentOpenMonth_And_QrIsolatedPerBranch()
    {
        using var ctx = CreateInMemoryContext(nameof(ClosedMonthReturn_PostsInCurrentOpenMonth_And_QrIsolatedPerBranch));
        var (_, cat, sup, cash1, c1) = await SeedBranchAsync(ctx, 1, 5000m);
        var (_, _, _, cash2, c2) = await SeedBranchAsync(ctx, 2, 5000m);
        var clock = new FakeClock { UtcNow = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc) };
        var activeDrawer = await ctx.DailyClosings.FirstAsync(d => d.BranchId == 1 && d.Status == CashDrawerStatus.Open);
        activeDrawer.ClosingDate = clock.CairoToday;
        await ctx.SaveChangesAsync();

        await ctx.MonthClosings.AddAsync(new MonthClosing { BranchId = 1, Month = 5, Year = 2026, IsLocked = true, NetProfit = 1234m });
        var jcMay = new JobCard { BranchId = 1, JobNumber = "JOB-MAY", ClientId = c1.Id, CustomerName = c1.Name, CarPlate = "1", TotalAmount = 300m, PaidAmount = 300m, InsertDate = new DateTime(2026, 5, 10) };
        var jcBranch2 = new JobCard { BranchId = 2, JobNumber = "JOB-B2", ClientId = c2.Id, CustomerName = c2.Name, CarPlate = "2", TotalAmount = 300m, PaidAmount = 300m, DocumentToken = "OHDA:JC:SECRET-B2" };
        await ctx.JobCards.AddRangeAsync(jcMay, jcBranch2);
        await ctx.SaveChangesAsync();

        var svc = new JobCardService { BranchId = 1, JobCardId = jcMay.Id, ServiceName = "فحص", Price = 300m };
        await ctx.JobCardServices.AddAsync(svc);
        await ctx.SaveChangesAsync();

        var retCtrl = new ReturnsController(ctx, new InventoryAllocationService(ctx, clock), clock, MockRepoWrapper());
        SetUser(retCtrl, 1);

        // Return on closed May job posts in June 2026
        var rawRes = await retCtrl.Create(new ProductReturnCreateDto
        {
            ReturnType = ProductReturnType.ClientReturn,
            OriginalJobCardId = jcMay.Id,
            RefundMethod = RefundMethod.CashRefund,
            FinancialAccountId = cash1.Id,
            Items = new() { new ProductReturnItemCreateDto { LineType = ReturnLineType.Service, JobCardServiceId = svc.Id, Quantity = 1, UnitPrice = 300m, ReturnAmountOverride = 300m } }
        });
        Assert.True(rawRes is OkObjectResult, ((rawRes as ObjectResult)?.Value as SingleObjectResponseModel)?.ReturnMessage ?? rawRes.GetType().Name);
        var res = (OkObjectResult)rawRes;
        var dto = ((SingleObjectResponseModel<ProductReturnDto>)res!.Value!).SingleObject!;
        Assert.Equal(6, dto.ReturnDate.Month);
        Assert.Equal(1234m, (await ctx.MonthClosings.FirstAsync(m => m.Month == 5)).NetProfit);

        // Cross-branch QR search returns nothing for Branch 1
        var findB2 = await retCtrl.FindInvoicesForReturn("OHDA:JC:SECRET-B2", null) as OkObjectResult;
        var list = ((ListOfObjectsResponseModel<ReturnableInvoiceSearchResultDto>)findB2!.Value!).Objects;
        Assert.Empty(list);
    }

    [Fact]
    public async Task PosCatalog_ShowsPurchasedImmediately_HidesDrafts_BlocksUnpriced_And_NormalizesArabic()
    {
        using var ctx = CreateInMemoryContext(nameof(PosCatalog_ShowsPurchasedImmediately_HidesDrafts_BlocksUnpriced_And_NormalizesArabic));
        var (_, cat, sup, cash, _) = await SeedBranchAsync(ctx, 1, 50000m);

        // 120 existing products to exceed the old Take(100) trap
        for (int i = 1; i <= 120; i++)
        {
            await ctx.Products.AddAsync(new Product { BranchId = 1, Name = $"صنف قديم {i}", SKU = $"P-{i:D6}", CategoryId = cat.Id, Unit = "قطعة", UnitPrice = 10m });
        }
        await ctx.SaveChangesAsync();

        var purCtrl = new PurchasesController(ctx, MockEnv(), MockRepoWrapper());
        SetUser(purCtrl, 1);

        // 1. Draft purchase item must have 0 stock & not be sellable
        await purCtrl.Create(new PurchaseCreateDto
        {
            SupplierId = sup.Id,
            IsDraft = true,
            Items = new() { new PurchaseItemCreateDto { NewProductName = "صنف مسودة فقط", NewProductCategoryId = cat.Id, Quantity = 5, UnitCost = 50, NewSellingPrice = 80 } }
        });
        Assert.False(await ctx.Products.AnyAsync(p => p.Name == "صنف مسودة فقط"));

        // 2. Posted purchase unpriced item with Arabic variants "إطار هانكوك"
        await purCtrl.Create(new PurchaseCreateDto
        {
            SupplierId = sup.Id,
            PaidAmount = 500m,
            FinancialAccountId = cash.Id,
            Items = new() { new PurchaseItemCreateDto { NewProductName = "إطار هانكوك", NewProductCategoryId = cat.Id, Quantity = 5, UnitCost = 100 } }
        });

        var alloc = new InventoryAllocationService(ctx, new FakeClock());
        var posCtrl = new PosController(ctx, alloc);
        SetUser(posCtrl, 1);

        // Query using normalized variant without hamza "اطار"
        var catRes = await posCtrl.GetPosCatalog("اطار") as OkObjectResult;
        Assert.NotNull(catRes);
        dynamic obj = catRes!.Value!;
        var items = (IEnumerable<PosProductCatalogItemDto>)obj.Objects;
        var tire = Assert.Single(items);
        Assert.Equal(5m, tire.SellableQuantity);
        Assert.True(tire.IsUnpriced);

        // Unpriced checkout blocked
        var blocked = await posCtrl.CreateSale(new PosSaleCreateDto { FinancialAccountId = cash.Id, Items = new() { new PosSaleItemDto { ProductId = tire.Id, Quantity = 1 } } });
        Assert.IsType<BadRequestObjectResult>(blocked);

        // Set quick price -> checkout succeeds
        await posCtrl.QuickUpdateProductPrice(tire.Id, new QuickPriceUpdateDto { SellingPrice = 250m });
        var ok = await posCtrl.CreateSale(new PosSaleCreateDto { FinancialAccountId = cash.Id, Items = new() { new PosSaleItemDto { ProductId = tire.Id, Quantity = 1 } } });
        Assert.IsType<OkObjectResult>(ok);
    }

    [Fact]
    public async Task ExpiryAndDamage_AutoWriteOffIdempotent_ManualDamage_And_ProfitImpact()
    {
        using var ctx = CreateInMemoryContext(nameof(ExpiryAndDamage_AutoWriteOffIdempotent_ManualDamage_And_ProfitImpact));
        var (branch, cat, sup, cash, _) = await SeedBranchAsync(ctx, 1, 50000m);
        branch.AutoPostExpiredDamage = true;
        branch.DamageApprovalThreshold = 100000m;
        var clock = new FakeClock { UtcNow = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc) };

        var prod = new Product { BranchId = 1, Name = "مادة كيميائية", SKU = "P-000050", CategoryId = cat.Id, Unit = "علبة", HasExpiryDate = true, UnitPrice = 100m, PurchasePrice = 50m };
        await ctx.Products.AddAsync(prod);
        await ctx.SaveChangesAsync();

        var purCtrl = new PurchasesController(ctx, MockEnv(), MockRepoWrapper());
        SetUser(purCtrl, 1);
        await purCtrl.Create(new PurchaseCreateDto
        {
            SupplierId = sup.Id,
            PaidAmount = 800m,
            FinancialAccountId = cash.Id,
            Items = new()
            {
                new PurchaseItemCreateDto { ProductId = prod.Id, Quantity = 10, UnitCost = 50m, ExpiryDate = new DateTime(2026, 6, 10) },
                new PurchaseItemCreateDto { ProductId = prod.Id, Quantity = 6, UnitCost = 50m, ExpiryDate = new DateTime(2026, 12, 31) }
            }
        });

        // Advance clock past 2026-06-10
        clock.UtcNow = new DateTime(2026, 6, 11, 0, 10, 0, DateTimeKind.Utc);
        var wo = new ExpiryWriteOffService(ctx, clock, NullLogger<ExpiryWriteOffService>.Instance);
        int count1 = await wo.ProcessExpiredBatchesAsync(1);
        int count2 = await wo.ProcessExpiredBatchesAsync(1); // Idempotent second call!
        Assert.Equal(1, count1);
        Assert.Equal(0, count2);

        // Manual damage on remaining 6 good units -> 6 * 50 = 300 loss, total loss = 500 + 300 = 800
        var dmgCtrl = new DamageController(ctx, clock, MockEnv(), MockRepoWrapper(), wo);
        SetUser(dmgCtrl, 1);
        var goodBatch = await ctx.ProductBatches.FirstAsync(b => b.ProductId == prod.Id && b.QuantityRemaining > 0);
        await dmgCtrl.Create(new DamageCreateDto { ProductId = prod.Id, BatchId = goodBatch.Id, Quantity = 6m, Reason = DamageReason.BrokenInStorage });

        Assert.Equal(0m, (await ctx.Products.FirstAsync(p => p.Id == prod.Id)).CurrentQuantity);
        var mcCtrl = new MonthClosingController(ctx);
        SetUser(mcCtrl, 1);
        var preview = await mcCtrl.GetMonthClosingPreview(6, 2026) as OkObjectResult;
        var pObj = ((SingleObjectResponseModel<Contracts.DTOs.Closing.MonthClosingSummaryDto>)preview!.Value!).SingleObject!;
        Assert.Equal(800m, pObj.TotalDamageLoss);
        Assert.Equal(-800m, pObj.NetProfit);
    }

    [Fact]
    public async Task UniversalExcelImport_ImportsDraftOnlyAndZeroProductStock()
    {
        using var ctx = CreateInMemoryContext(nameof(UniversalExcelImport_ImportsDraftOnlyAndZeroProductStock));
        var (_, _, sup, _, _) = await SeedBranchAsync(ctx, 1, 5000m);

        // Test UniversalImport products -> zero stock
        var impCtrl = new UniversalImportController(ctx, MockRepoWrapper());
        SetUser(impCtrl, 1);
        var catRes = await impCtrl.Commit("products", new UniversalImportController.CommitImportRequest
        {
            Rows = new() { new UniversalImportController.ImportRowPreview { RowNumber = 3, Status = "valid", Data = new() { ["Name"] = "فلتر مستورد", ["Category"] = "فلاتر", ["SellingPrice"] = "120" } } }
        });
        Assert.IsType<OkObjectResult>(catRes);
        var importedProd = await ctx.Products.FirstAsync(p => p.Name == "فلتر مستورد");
        Assert.Equal(0m, importedProd.CurrentQuantity);

        // Opening purchases import -> Draft only, 0 stock until posted
        var opRes = await impCtrl.Commit("opening_purchases", new UniversalImportController.CommitImportRequest
        {
            SupplierId = sup.Id,
            Rows = new() { new UniversalImportController.ImportRowPreview { RowNumber = 3, Status = "valid", Data = new() { ["ProductCodeOrName"] = importedProd.SKU, ["Quantity"] = "15", ["UnitCost"] = "80" } } }
        });
        Assert.IsType<OkObjectResult>(opRes);
        Assert.Equal(0m, (await ctx.Products.FirstAsync(p => p.Id == importedProd.Id)).CurrentQuantity);
        Assert.True(await ctx.Purchases.AnyAsync(p => p.IsDraft));
    }

    [Fact]
    public async Task BranchNameLock_NonSuperAdminCannotRename_And_PdfHtmlRendersArabic()
    {
        using var ctx = CreateInMemoryContext(nameof(BranchNameLock_NonSuperAdminCannotRename_And_PdfHtmlRendersArabic));
        var (branch, _, _, _, _) = await SeedBranchAsync(ctx, 1, 1000m);

        var bCtrl = new BranchesController(MockRepoWrapper(), ctx);
        SetUser(bCtrl, 1, role: "Admin");
        await bCtrl.UpdateSettings(new BranchSettingsDto { Name = "اسم مزور", Address = "مدينة نصر" });
        Assert.Equal("فرع 1", (await ctx.Branches.FirstAsync(b => b.Id == 1)).Name);
        Assert.Equal("مدينة نصر", (await ctx.Branches.FirstAsync(b => b.Id == 1)).Address);

        SetUser(bCtrl, 1, role: "SuperAdmin");
        await bCtrl.UpdateSettings(new BranchSettingsDto { Name = "الاسم المرخص الجديد" });
        Assert.Equal("الاسم المرخص الجديد", (await ctx.Branches.FirstAsync(b => b.Id == 1)).Name);

        var pdf = new PdfRenderService();
        string html = pdf.BuildDocumentHtml(branch, new PdfDocumentModel
        {
            DocTitle = "فاتورة ضريبية",
            DocNumber = "JOB-1",
            DocDate = "2026-06-15",
            QrToken = "OHDA:JC:1:TEST",
            Columns = new() { new() { Header = "الصنف" }, new() { Header = "السعر" } },
            Rows = new() { new() { "زيت محرك", "500" } }
        });
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("<svg", html);
        Assert.Contains("فاتورة ضريبية", html);
    }

    [Fact]
    public async Task StockInvariant_PropertyTest_CurrentQtyAlwaysMatchesBatchesAndMovements()
    {
        using var ctx = CreateInMemoryContext(nameof(StockInvariant_PropertyTest_CurrentQtyAlwaysMatchesBatchesAndMovements));
        var (_, cat, sup, cash, client) = await SeedBranchAsync(ctx, 1, 50000m);
        var clock = new FakeClock();
        var prod = new Product { BranchId = 1, Name = "صنف اختبار التطابق", SKU = "P-INV-1", CategoryId = cat.Id, Unit = "قطعة", UnitPrice = 200m, PurchasePrice = 100m };
        await ctx.Products.AddAsync(prod);
        await ctx.SaveChangesAsync();

        var purCtrl = new PurchasesController(ctx, MockEnv(), MockRepoWrapper());
        SetUser(purCtrl, 1);
        await purCtrl.Create(new PurchaseCreateDto { SupplierId = sup.Id, PaidAmount = 2000m, FinancialAccountId = cash.Id, Items = new() { new PurchaseItemCreateDto { ProductId = prod.Id, Quantity = 20, UnitCost = 100m } } });

        var alloc = new InventoryAllocationService(ctx, clock);
        var posCtrl = new PosController(ctx, alloc);
        SetUser(posCtrl, 1);
        var saleRes = await posCtrl.CreateSale(new PosSaleCreateDto { ClientId = client.Id, FinancialAccountId = cash.Id, PaymentMethod = PaymentMethod.Cash, Items = new() { new PosSaleItemDto { ProductId = prod.Id, Quantity = 7, UnitPrice = 200m } } }) as OkObjectResult;
        var posDto = ((SingleObjectResponseModel<PosInvoiceDto>)saleRes!.Value!).SingleObject!;

        // Customer returns 2 restocked + 1 damaged
        var retCtrl = new ReturnsController(ctx, alloc, clock, MockRepoWrapper());
        SetUser(retCtrl, 1);
        await retCtrl.Create(new ProductReturnCreateDto
        {
            ReturnType = ProductReturnType.ClientReturn,
            OriginalPosInvoiceId = posDto.Id,
            RefundMethod = RefundMethod.AccountBalance,
            Items = new()
            {
                new ProductReturnItemCreateDto { LineType = ReturnLineType.Product, PosInvoiceItemId = posDto.Items[0].Id, ProductId = prod.Id, Quantity = 2, UnitPrice = 200m, RestockToInventory = true },
                new ProductReturnItemCreateDto { LineType = ReturnLineType.Product, PosInvoiceItemId = posDto.Items[0].Id, ProductId = prod.Id, Quantity = 1, UnitPrice = 200m, RestockToInventory = false }
            }
        });

        // Damage 3 units from batch
        var batch = await ctx.ProductBatches.FirstAsync(b => b.ProductId == prod.Id);
        var dmgCtrl = new DamageController(ctx, clock, MockEnv(), MockRepoWrapper(), new ExpiryWriteOffService(ctx, clock, NullLogger<ExpiryWriteOffService>.Instance));
        SetUser(dmgCtrl, 1);
        await dmgCtrl.Create(new DamageCreateDto { ProductId = prod.Id, BatchId = batch.Id, Quantity = 3m, Reason = DamageReason.BrokenInHandling });

        // Check Invariant: 20 purchased - 7 sold + 2 restocked - 3 damaged = 12
        var dbProd = await ctx.Products.FirstAsync(p => p.Id == prod.Id);
        decimal batchSum = await ctx.ProductBatches.Where(b => b.ProductId == prod.Id && !b.IsDeleted).SumAsync(b => b.QuantityRemaining);
        var moves = await ctx.StockMovements.Where(m => m.ProductId == prod.Id && !m.IsDeleted).ToListAsync();
        decimal moveSum = moves.Sum(m => m.MovementType is StockMovementType.PurchaseIn or StockMovementType.CustomerReturnIn ? m.Quantity : -m.Quantity);

        Assert.Equal(12m, dbProd.CurrentQuantity);
        Assert.Equal(dbProd.CurrentQuantity, batchSum);
        Assert.Equal(dbProd.CurrentQuantity, moveSum);
    }

    [Fact]
    public async Task ClientImport_PreviousClientsWithVehicleAndDebt_ImportsAndSyncsSuccessfully()
    {
        using var ctx = CreateInMemoryContext(nameof(ClientImport_PreviousClientsWithVehicleAndDebt_ImportsAndSyncsSuccessfully));
        await SeedBranchAsync(ctx, 1, 0m);

        var controller = new UniversalImportController(ctx, MockRepoWrapper());
        SetUser(controller, 1, role: "Admin");

        var commitReq = new UniversalImportController.CommitImportRequest
        {
            DuplicateStrategy = "update",
            Rows = new List<UniversalImportController.ImportRowPreview>
            {
                new()
                {
                    RowNumber = 3,
                    SheetName = "بيانات العملاء السابقين والمركبات",
                    Status = "valid",
                    Data = new Dictionary<string, string>
                    {
                        { "اسم العميل *", "أحمد محمود السابق" },
                        { "رقم الهاتف *", "01099887766" },
                        { "رقم اللوحة", "س ص ع 123" },
                        { "ماركة السيارة", "تويوتا" },
                        { "الموديل والطراز", "كورولا 2021" },
                        { "سنة الصنع", "2021" },
                        { "الرصيد السابق (مديونية سابقة)", "1500" },
                        { "العنوان", "مدينة نصر" },
                        { "ملاحظات", "عميل قديم" }
                    }
                }
            }
        };

        var actionResult = await controller.Commit("clients", commitReq);
        var okResult = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(actionResult);
        var response = Assert.IsType<SingleObjectResponseModel<object>>(okResult.Value);
        Assert.True(response.IsDone);

        var client = await ctx.Clients.Include(c => c.Vehicles).FirstOrDefaultAsync(c => c.Phone == "01099887766");
        Assert.NotNull(client);
        Assert.Equal("أحمد محمود السابق", client.Name);
        Assert.Equal(1500m, client.OpeningBalance);
        Assert.Equal(1500m, client.CurrentBalance);
        Assert.Equal("س ص ع 123", client.CarPlate);
        Assert.Equal("تويوتا كورولا 2021", client.CarModel);

        var vehicle = client.Vehicles.FirstOrDefault();
        Assert.NotNull(vehicle);
        Assert.Equal("س ص ع 123", vehicle.PlateNumber);
        Assert.Equal("تويوتا", vehicle.Brand);
        Assert.Equal("كورولا 2021", vehicle.Model);
    }

    [Fact]
    public async Task WhatsApp_Reminders_CarReady_And_Invoice_Automation_Works()
    {
        using var ctx = CreateInMemoryContext(nameof(WhatsApp_Reminders_CarReady_And_Invoice_Automation_Works));
        var (branch, _, _, _, _) = await SeedBranchAsync(ctx, 1, 50000m);
        branch.Name = "مركز الرواد لصيانة السيارات";
        branch.ContactPhone = "01000000000";

        var client = new Client
        {
            BranchId = 1,
            Name = "عميل تجريبي",
            Phone = "01012345678",
            CarPlate = "أ ب ج 123",
            CarModel = "كيا سبورتاج"
        };
        await ctx.Clients.AddAsync(client);

        var bay = new Bay { BranchId = 1, Name = "الرافعة 1", SortOrder = 1 };
        await ctx.Bays.AddAsync(bay);

        var booking = new Booking
        {
            BranchId = 1,
            BookingNumber = "BK-TEST-001",
            ClientId = client.Id,
            Client = client,
            BayId = bay.Id,
            Bay = bay,
            BookingDate = DateTime.UtcNow.Date.AddDays(1),
            StartTime = new TimeSpan(10, 0, 0),
            EndTime = new TimeSpan(11, 0, 0),
            Status = BookingStatus.Confirmed
        };
        await ctx.Bookings.AddAsync(booking);

        var job = new JobCard
        {
            BranchId = 1,
            JobNumber = "JC-TEST-001",
            BookingId = booking.Id,
            ClientId = client.Id,
            Client = client,
            CustomerName = client.Name,
            CustomerPhone = client.Phone,
            CarPlate = client.CarPlate,
            CarModel = client.CarModel,
            TotalAmount = 2500m,
            PaidAmount = 2500m,
            RemainingBalance = 0m,
            Status = JobCardStatus.Done,
            DocumentToken = "TEST-TOKEN-123"
        };
        await ctx.JobCards.AddAsync(job);
        await ctx.SaveChangesAsync();

        var outbox = new OutboxService(ctx);
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var mockHttpFactory = new Moq.Mock<System.Net.Http.IHttpClientFactory>();
        var logger = new Microsoft.Extensions.Logging.Abstractions.NullLogger<WhatsAppService>();
        var waService = new WhatsAppService(ctx, outbox, config, mockHttpFactory.Object, logger);

        // 1. Test Booking Reminder
        var reminderResult = await waService.SendBookingReminderAsync(booking.Id, 1);
        Assert.True(reminderResult.Success);
        Assert.Equal("201012345678", reminderResult.RecipientPhone);
        Assert.Contains("تذكيرك بموعد حجز صيانة سيارتكم", reminderResult.MessageText);
        Assert.StartsWith("https://wa.me/201012345678?text=", reminderResult.WhatsAppUrl);
        Assert.NotNull(booking.ReminderSentAt);

        // 2. Test Car Ready Notification
        var carReadyResult = await waService.SendCarReadyNotificationAsync(job.Id, 1);
        Assert.True(carReadyResult.Success);
        Assert.Contains("تم الانتهاء من صيانة وفحص سيارتكم", carReadyResult.MessageText);
        Assert.Contains(job.JobNumber, carReadyResult.MessageText);
        Assert.StartsWith("https://wa.me/201012345678?text=", carReadyResult.WhatsAppUrl);

        // 3. Test Invoice Notification with Direct PDF and Clean Arabic
        var invoiceResult = await waService.SendInvoiceNotificationAsync(job.Id, 1, "https://myworkshop.com");
        Assert.True(invoiceResult.Success);
        Assert.Contains("الفاتورة الضريبية لصيانة سيارتكم", invoiceResult.MessageText);
        Assert.Equal("https://myworkshop.com/api/ReportsPdf/public/jobcard/TEST-TOKEN-123", invoiceResult.PublicInvoicePdfUrl);

        // Verify outbox queued events
        var events = await ctx.OutboxEvents.ToListAsync();
        Assert.Contains(events, e => e.EventType == "WhatsAppBookingReminder");
        Assert.Contains(events, e => e.EventType == "WhatsAppCarReady");
        Assert.Contains(events, e => e.EventType == "WhatsAppInvoiceSent");
    }
}
