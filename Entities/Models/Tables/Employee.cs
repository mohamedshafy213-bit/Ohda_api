using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class Employee : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string JobTitle { get; set; } = "فني صيانة";
    public DateTime HireDate { get; set; } = DateTime.UtcNow;
    public decimal BaseSalary { get; set; } = 0;
    public decimal CommissionRate { get; set; } = 0;
    public bool IsActive { get; set; } = true;
    public string? NationalId { get; set; }
    public string? Notes { get; set; }

    public ICollection<EmployeeAttendance> Attendances { get; set; } = new List<EmployeeAttendance>();
    public ICollection<Payroll> Payrolls { get; set; } = new List<Payroll>();
}
