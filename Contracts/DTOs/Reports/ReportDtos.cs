namespace Contracts.DTOs.Reports;

public class CustomerSpendingReportItemDto
{
    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string ClientType { get; set; } = string.Empty;
    public decimal TotalSpent { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal RemainingBalance { get; set; }
    public int VisitsCount { get; set; }
    public DateTime? LastVisitDate { get; set; }
    public int DaysSinceLastVisit { get; set; }
    public bool IsInactive { get; set; }
}

public class CustomerAcquisitionItemDto
{
    public string MonthName { get; set; } = string.Empty;
    public int Month { get; set; }
    public int Year { get; set; }
    public int NewCustomersCount { get; set; }
    public int VisitsCount { get; set; }
}

public class BookingsReportDto
{
    public int TotalBookings { get; set; }
    public int ConfirmedCount { get; set; }
    public int InProgressCount { get; set; }
    public int CompletedCount { get; set; }
    public int CancelledCount { get; set; }
    public int NoShowCount { get; set; }
    public double NoShowRate { get; set; }

    public List<BookingSourceStatDto> BySource { get; set; } = new();
    public List<BayUtilizationStatDto> ByBay { get; set; } = new();
    public List<DailyBookingTrendDto> DailyTrend { get; set; } = new();
}

public class BookingSourceStatDto
{
    public string SourceName { get; set; } = string.Empty;
    public int Count { get; set; }
    public double Percentage { get; set; }
}

public class BayUtilizationStatDto
{
    public int BayId { get; set; }
    public string BayName { get; set; } = string.Empty;
    public int BookingsCount { get; set; }
    public double TotalBookedHours { get; set; }
    public double UtilizationPercentage { get; set; }
}

public class DailyBookingTrendDto
{
    public DateTime Date { get; set; }
    public string FormattedDate { get; set; } = string.Empty;
    public int BookingsCount { get; set; }
    public int CompletedCount { get; set; }
}

public class RemindersConversionReportDto
{
    public int TotalReminders { get; set; }
    public int PendingCount { get; set; }
    public int ContactedCount { get; set; }
    public int BookedCount { get; set; }
    public int DismissedCount { get; set; }
    public double ConversionRate { get; set; }

    public List<ServiceReminderConversionStatDto> ByService { get; set; } = new();
}

public class ServiceReminderConversionStatDto
{
    public int WorkshopServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public int TotalReminders { get; set; }
    public int BookedCount { get; set; }
    public double ConversionRate { get; set; }
}

public class CrmSummaryKpisDto
{
    public int TotalCustomers { get; set; }
    public int TotalVehicles { get; set; }
    public decimal TotalRevenue { get; set; }
    public decimal TotalReceivables { get; set; }
    public int ActiveBookingsToday { get; set; }
    public int DueRemindersCount { get; set; }
    public int OpenFollowUpsCount { get; set; }
}

public class StockByCategoryReportDto
{
    public int TotalProducts { get; set; }
    public decimal TotalQuantity { get; set; }
    public decimal TotalCostValue { get; set; }
    public decimal TotalSellingValue { get; set; }
    public decimal GrossMarginPercentage => TotalSellingValue > 0 
        ? Math.Round(((TotalSellingValue - TotalCostValue) / TotalSellingValue) * 100, 1) 
        : 0;

    public List<StockByCategoryItemDto> Items { get; set; } = new();
}

public class StockByCategoryItemDto
{
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public int ProductsCount { get; set; }
    public decimal TotalQuantity { get; set; }
    public decimal TotalCostValue { get; set; }
    public decimal TotalSellingValue { get; set; }
}
