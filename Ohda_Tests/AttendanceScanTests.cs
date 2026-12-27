using Contracts.DTOs.HR;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Interfaces;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using Service_API.Controllers;

namespace Ohda_Tests;

public class AttendanceScanTests
{
    private static (RepositoryContext db, EmployeeController controller, Mock<IBranchClock> clock) Create()
    {
        var tenant = new Mock<ICurrentTenant>();
        tenant.SetupGet(t => t.BranchId).Returns(1);
        tenant.SetupGet(t => t.IsSuperAdmin).Returns(true);
        var db = new RepositoryContext(new DbContextOptionsBuilder<RepositoryContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            new ConfigurationBuilder().Build(), null, tenant.Object);
        var clock = new Mock<IBranchClock>();
        clock.Setup(c => c.GetLocalNowAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DateTime(2026, 12, 27, 0, 30, 0));
        clock.SetupGet(c => c.UtcNow).Returns(new DateTime(2026, 12, 26, 22, 30, 0, DateTimeKind.Utc));
        var controller = new EmployeeController(db, clock.Object) {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        db.Employees.Add(new Employee { Id = 7, BranchId = 1, Name = "Test", UserId = 20 });
        db.SaveChanges();
        return (db, controller, clock);
    }

    private static AttendanceScanDto Scan(string action = "checkIn", string kind = "employee", string id = "7")
        => new() { Type = "ohda-person", Version = 1, Kind = kind, Id = id, Action = action };

    [Fact]
    public async Task CheckInUsesBranchDayAndLeavesCheckoutEmptyIncludingReadback()
    {
        var (db, controller, _) = Create();
        using (db) {
            Assert.IsType<OkObjectResult>(await controller.ScanAttendance(Scan()));
            var row = await db.EmployeeAttendances.SingleAsync();
            Assert.Equal(new DateTime(2026, 12, 27), row.AttendanceDate);
            Assert.Equal("00:30:00", row.CheckInTime);
            Assert.Null(row.CheckOutTime);
            var result = Assert.IsType<OkObjectResult>(await controller.GetAttendance(row.AttendanceDate));
            var data = Assert.IsType<ListOfObjectsResponseModel<AttendanceRecordDto>>(result.Value);
            Assert.Null(Assert.Single(data.Objects).CheckOutTime);
        }
    }

    [Fact]
    public async Task RepeatedCheckInAndCheckoutPreserveFirstTimes()
    {
        var (db, controller, clock) = Create();
        using (db) {
            await controller.ScanAttendance(Scan());
            clock.Setup(c => c.GetLocalNowAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(new DateTime(2026, 12, 27, 10, 0, 0));
            await controller.ScanAttendance(Scan());
            await controller.ScanAttendance(Scan("checkOut"));
            clock.Setup(c => c.GetLocalNowAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(new DateTime(2026, 12, 27, 11, 0, 0));
            await controller.ScanAttendance(Scan("checkOut"));
            var row = await db.EmployeeAttendances.SingleAsync();
            Assert.Equal("00:30:00", row.CheckInTime);
            Assert.Equal("10:00:00", row.CheckOutTime);
        }
    }

    [Fact]
    public async Task CheckoutWithoutCheckInIsRejected()
    {
        var (db, controller, _) = Create();
        using (db) {
            Assert.IsType<ConflictObjectResult>(await controller.ScanAttendance(Scan("checkOut")));
            Assert.Empty(db.EmployeeAttendances);
        }
    }

    [Fact]
    public async Task UserBadgeResolvesLinkedEmployee()
    {
        var (db, controller, _) = Create();
        using (db) {
            Assert.IsType<OkObjectResult>(await controller.ScanAttendance(Scan(kind: "user", id: "20")));
            Assert.Equal(7, (await db.EmployeeAttendances.SingleAsync()).EmployeeId);
        }
    }

    [Theory]
    [InlineData("user", "7")]
    [InlineData("employee", "999")]
    [InlineData("inventory", "7")]
    public async Task UnknownOrWrongKindDoesNotRecordAttendance(string kind, string id)
    {
        var (db, controller, _) = Create();
        using (db) {
            Assert.IsType<BadRequestObjectResult>(await controller.ScanAttendance(Scan(kind: kind, id: id)));
            Assert.Empty(db.EmployeeAttendances);
        }
    }

    [Fact]
    public async Task OtherBranchAndInactiveEmployeesAreRejected()
    {
        var (db, controller, _) = Create();
        using (db) {
            db.Employees.Add(new Employee { Id = 8, BranchId = 2, Name = "Other branch" });
            db.Employees.Add(new Employee { Id = 9, BranchId = 1, Name = "Inactive", IsActive = false });
            await db.SaveChangesAsync();
            Assert.IsType<BadRequestObjectResult>(await controller.ScanAttendance(Scan(id: "8")));
            Assert.IsType<BadRequestObjectResult>(await controller.ScanAttendance(Scan(id: "9")));
            Assert.Empty(db.EmployeeAttendances);
        }
    }
}
