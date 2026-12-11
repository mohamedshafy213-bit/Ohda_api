using Entities.Models.BaseTables;
using Entities.Models.Extensions;
using Entities.Models.Interfaces;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Reflection;

namespace Entities.Models.Databases;

public class RepositoryContext : DbContext
{
    public virtual DbSet<Branch> Branches { get; set; } = null!;
    public virtual DbSet<PlatformAuditLog> PlatformAuditLogs { get; set; } = null!;
    public virtual DbSet<User> Users { get; set; } = null!;
    public virtual DbSet<Category> Categories { get; set; } = null!;
    public virtual DbSet<Supplier> Suppliers { get; set; } = null!;
    public virtual DbSet<Product> Products { get; set; } = null!;
    public virtual DbSet<Inventory> Inventories { get; set; } = null!;
    public virtual DbSet<Order> Orders { get; set; } = null!;
    public virtual DbSet<OrderDetail> OrderDetails { get; set; } = null!;
    public virtual DbSet<ScanTransaction> ScanTransactions { get; set; } = null!;
    public virtual DbSet<ProductExitRequest> ProductExitRequests { get; set; } = null!;
    public virtual DbSet<ProductEntryRequest> ProductEntryRequests { get; set; } = null!;
    public virtual DbSet<ProductExitRequestItem> ProductExitRequestItems { get; set; } = null!;
    public virtual DbSet<ProductEntryRequestItem> ProductEntryRequestItems { get; set; } = null!;
    public virtual DbSet<Page> Pages { get; set; } = null!;
    public virtual DbSet<UserPagePermission> UserPagePermissions { get; set; } = null!;
    public virtual DbSet<Notification> Notifications { get; set; } = null!;
    public virtual DbSet<UserGroup> UserGroups { get; set; } = null!;
    public virtual DbSet<GroupPagePermission> GroupPagePermissions { get; set; } = null!;
    public virtual DbSet<ProductItem> ProductItems { get; set; } = null!;
    public virtual DbSet<ApprovalConfig> ApprovalConfigs { get; set; } = null!;
    public virtual DbSet<Department> Departments { get; set; } = null!;
    public virtual DbSet<ProductState> ProductStates { get; set; } = null!;
    public virtual DbSet<WarehouseBin> WarehouseBins { get; set; } = null!;
    public virtual DbSet<UntrackedItem> UntrackedItems { get; set; } = null!;
    public virtual DbSet<Package> Packages { get; set; } = null!;
    public virtual DbSet<PackageItem> PackageItems { get; set; } = null!;
    public virtual DbSet<StockMovement> StockMovements { get; set; } = null!;
    public virtual DbSet<WorkshopService> WorkshopServices { get; set; } = null!;
    public virtual DbSet<WorkshopServiceConsumption> WorkshopServiceConsumptions { get; set; } = null!;
    public virtual DbSet<JobCard> JobCards { get; set; } = null!;
    public virtual DbSet<JobCardService> JobCardServices { get; set; } = null!;
    public virtual DbSet<JobCardProduct> JobCardProducts { get; set; } = null!;
    public virtual DbSet<JobCardPayment> JobCardPayments { get; set; } = null!;
    public virtual DbSet<Expense> Expenses { get; set; } = null!;
    public virtual DbSet<FixedExpenseTemplate> FixedExpenseTemplates { get; set; } = null!;
    public virtual DbSet<Employee> Employees { get; set; } = null!;
    public virtual DbSet<EmployeeAttendance> EmployeeAttendances { get; set; } = null!;
    public virtual DbSet<Payroll> Payrolls { get; set; } = null!;
    public virtual DbSet<EmployeeLoan> EmployeeLoans { get; set; } = null!;
    public virtual DbSet<EmployeeLoanInstallment> EmployeeLoanInstallments { get; set; } = null!;
    public virtual DbSet<EmployeeLeaveRequest> EmployeeLeaveRequests { get; set; } = null!;
    public virtual DbSet<FinancialAccount> FinancialAccounts { get; set; } = null!;
    public virtual DbSet<FinancialTransaction> FinancialTransactions { get; set; } = null!;
    public virtual DbSet<DailyClosing> DailyClosings { get; set; } = null!;
    public virtual DbSet<MonthClosing> MonthClosings { get; set; } = null!;
    public virtual DbSet<Period> Periods { get; set; } = null!;
    public virtual DbSet<Client> Clients { get; set; } = null!;
    public virtual DbSet<Purchase> Purchases { get; set; } = null!;
    public virtual DbSet<PurchaseItem> PurchaseItems { get; set; } = null!;
    public virtual DbSet<SupplierPayment> SupplierPayments { get; set; } = null!;
    public virtual DbSet<ClientPayment> ClientPayments { get; set; } = null!;
    public virtual DbSet<ProductReturn> ProductReturns { get; set; } = null!;
    public virtual DbSet<ProductReturnItem> ProductReturnItems { get; set; } = null!;
    public virtual DbSet<ProductBatch> ProductBatches { get; set; } = null!;
    public virtual DbSet<ProductPackage> ProductPackages { get; set; } = null!;
    public virtual DbSet<LookupType> LookupTypes { get; set; } = null!;
    public virtual DbSet<LookupValue> LookupValues { get; set; } = null!;
    public virtual DbSet<Vehicle> Vehicles { get; set; } = null!;
    public virtual DbSet<ClientTag> ClientTags { get; set; } = null!;
    public virtual DbSet<Estimate> Estimates { get; set; } = null!;
    public virtual DbSet<EstimateService> EstimateServices { get; set; } = null!;
    public virtual DbSet<EstimateProduct> EstimateProducts { get; set; } = null!;
    public virtual DbSet<ServiceReminder> ServiceReminders { get; set; } = null!;
    public virtual DbSet<FollowUpTask> FollowUpTasks { get; set; } = null!;
    public virtual DbSet<Bay> Bays { get; set; } = null!;
    public virtual DbSet<WorkingHoursConfig> WorkingHoursConfigs { get; set; } = null!;
    public virtual DbSet<HolidayDate> HolidayDates { get; set; } = null!;
    public virtual DbSet<Booking> Bookings { get; set; } = null!;
    public virtual DbSet<BookingService> BookingServices { get; set; } = null!;
    public virtual DbSet<OutboxEvent> OutboxEvents { get; set; } = null!;
    public virtual DbSet<PosInvoice> PosInvoices { get; set; } = null!;
    public virtual DbSet<PosInvoiceItem> PosInvoiceItems { get; set; } = null!;
    public virtual DbSet<DamageDocument> DamageDocuments { get; set; } = null!;

    protected readonly IConfiguration _configuration;
    protected readonly IHttpContextAccessor? _httpContextAccessor;
    protected readonly ICurrentTenant? _currentTenant;
    protected readonly ITenantService? _tenantService;
    protected readonly ICurrentBranch? _currentBranch;

    public bool IsDesignOrSeeding { get; set; }

    public int? CurrentBranchId => _currentTenant?.BranchId ?? (HasSupportAccess ? 1 : (int?)null);

    public int BranchFilterId => CurrentBranchId ?? (HasSupportAccess ? 1 : 0);

    public bool HasSupportAccess => _currentTenant?.IsSuperAdmin ?? false;

    public RepositoryContext(
        IConfiguration configuration,
        IHttpContextAccessor? httpContextAccessor = null,
        ICurrentTenant? currentTenant = null,
        ITenantService? tenantService = null,
        ICurrentBranch? currentBranch = null)
    {
        _configuration = configuration;
        _httpContextAccessor = httpContextAccessor;
        _currentTenant = currentTenant;
        _tenantService = tenantService;
        _currentBranch = currentBranch;
    }

    public RepositoryContext(
        DbContextOptions options,
        IConfiguration configuration,
        IHttpContextAccessor? httpContextAccessor = null,
        ICurrentTenant? currentTenant = null,
        ITenantService? tenantService = null,
        ICurrentBranch? currentBranch = null)
        : base(options)
    {
        _configuration = configuration;
        _httpContextAccessor = httpContextAccessor;
        _currentTenant = currentTenant;
        _tenantService = tenantService;
        _currentBranch = currentBranch;
    }

    protected void ApplyConfiguration(ModelBuilder modelBuilder, string[] namespaces)
    {
        var typesToRegister = Assembly.GetExecutingAssembly().GetTypes()
            .Where(t => t.GetInterfaces().Any(gi => gi.IsGenericType && gi.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>)))
            .Where(t => namespaces.Contains(t.Namespace))
            .OrderBy(t => Array.IndexOf(namespaces, t.Namespace))
            .ToList();

        foreach (var type in typesToRegister)
        {
            dynamic configurationInstance = Activator.CreateInstance(type)!;
            modelBuilder.ApplyConfiguration(configurationInstance);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<PackageItem>(entity =>
        {
            entity.HasOne(pi => pi.Package)
                .WithMany(p => p.Items)
                .HasForeignKey(pi => pi.PackageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(pi => pi.TrackedProduct)
                .WithMany()
                .HasForeignKey(pi => pi.TrackedProductId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(pi => pi.UntrackedItem)
                .WithMany()
                .HasForeignKey(pi => pi.UntrackedItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductExitRequestItem>(entity =>
        {
            entity.HasOne(pi => pi.Product)
                .WithMany()
                .HasForeignKey(pi => pi.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseItem>(entity =>
        {
            entity.HasOne(pi => pi.Batch)
                .WithOne(b => b.PurchaseItem)
                .HasForeignKey<PurchaseItem>(pi => pi.BatchId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ProductBatch>(entity =>
        {
            entity.HasOne(b => b.Product)
                .WithMany(p => p.Batches)
                .HasForeignKey(b => b.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(b => new { b.ProductId, b.QuantityRemaining, b.ExpiryDate })
                .HasDatabaseName("ix_product_batches_allocation");
            entity.HasIndex(b => new { b.BranchId, b.ProductId, b.QuantityRemaining })
                .HasDatabaseName("ix_product_batches_branch_product");
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasIndex(p => new { p.BranchId, p.IsDeleted })
                .HasDatabaseName("ix_products_branch_deleted");
            entity.HasIndex(p => p.Barcode)
                .HasDatabaseName("ix_products_barcode");
            entity.HasIndex(p => p.SKU)
                .HasDatabaseName("ix_products_sku");
            entity.HasIndex(p => p.CategoryId)
                .HasDatabaseName("ix_products_category_id");
        });

        modelBuilder.Entity<StockMovement>(entity =>
        {
            entity.HasIndex(sm => new { sm.ProductId, sm.MovementDate })
                .HasDatabaseName("ix_stock_movements_product_date");
            entity.HasIndex(sm => new { sm.BranchId, sm.MovementDate })
                .HasDatabaseName("ix_stock_movements_branch_date");
        });

        modelBuilder.Entity<WarehouseBin>(entity =>
        {
            entity.HasIndex(wb => wb.DepartmentId)
                .HasDatabaseName("ix_warehouse_bins_dept_id");
            entity.HasIndex(wb => wb.Code)
                .HasDatabaseName("ix_warehouse_bins_code");
        });

        modelBuilder.Entity<ProductPackage>(entity =>
        {
            entity.HasOne(pk => pk.Product)
                .WithMany(p => p.Packages)
                .HasForeignKey(pk => pk.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<JobCard>(entity =>
        {
            entity.HasOne(j => j.Booking)
                .WithMany()
                .HasForeignKey(j => j.BookingId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(j => new { j.BranchId, j.BookingId }).IsUnique();
            entity.HasIndex(j => j.IsHistorical);
        });

        modelBuilder.Entity<JobCardProduct>(entity =>
        {
            entity.HasOne(jp => jp.Product)
                .WithMany()
                .HasForeignKey(jp => jp.ProductId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Vehicle>(entity =>
        {
            entity.HasIndex(v => new { v.BranchId, v.NormalizedPlate });
        });
    }

    private void EnforceTenantSecurityAndAudit()
    {
        var entries = ChangeTracker.Entries().ToList();
        var currentBranchId = CurrentBranchId;
        var userCode = _currentTenant?.UserId?.ToString() ?? _httpContextAccessor?.HttpContext?.User?.Identity?.Name;
        bool isSuperAdmin = HasSupportAccess;

        foreach (var entry in entries)
        {
            if (entry.Entity is ITenantEntity tenantEntity)
            {
                if (entry.State == EntityState.Added)
                {
                    if (currentBranchId.HasValue && currentBranchId.Value > 0 && !isSuperAdmin)
                    {
                        // Cross-tenant protection: strictly ensure record belongs to the user's authentic branch
                        tenantEntity.BranchId = currentBranchId.Value;
                    }
                    else if (tenantEntity.BranchId == 0)
                    {
                        if (currentBranchId.HasValue && currentBranchId.Value > 0)
                        {
                            tenantEntity.BranchId = currentBranchId.Value;
                        }
                        else
                        {
                            // Avoid fatal foreign key conflict in SQL Server when branch context is uninitialized (e.g. background tasks)
                            tenantEntity.BranchId = 1;
                        }
                    }
                }
                else if (entry.State == EntityState.Modified)
                {
                    var branchIdProp = entry.Property(nameof(ITenantEntity.BranchId));
                    if (branchIdProp.IsModified && !Equals(branchIdProp.OriginalValue, branchIdProp.CurrentValue) && !isSuperAdmin)
                    {
                        throw new InvalidOperationException("Altering BranchId of an existing record is prohibited.");
                    }
                }
            }

            if (entry.Entity is ISoftDelete softDelete)
            {
                if (entry.State == EntityState.Added)
                {
                    if (entry.Entity is BaseTable baseTable)
                    {
                        baseTable.InsertDate ??= DateTime.UtcNow;
                        baseTable.InsertUserCode ??= userCode;
                    }
                }
                else if (entry.State == EntityState.Modified)
                {
                    if (entry.Entity is BaseTable baseTable)
                    {
                        baseTable.LastUpdate = DateTime.UtcNow;
                        baseTable.UpdateUserCode = userCode;
                    }
                }
                else if (entry.State == EntityState.Deleted)
                {
                    entry.State = EntityState.Modified;
                    softDelete.IsDeleted = true;
                    if (entry.Entity is BaseTable baseTable)
                    {
                        baseTable.DeleteDate = DateTime.UtcNow;
                        baseTable.DeleteUserCode = userCode;
                    }
                }
            }
        }
    }

    public override int SaveChanges()
    {
        EnforceTenantSecurityAndAudit();
        return base.SaveChanges();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceTenantSecurityAndAudit();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnforceTenantSecurityAndAudit();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceTenantSecurityAndAudit();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
