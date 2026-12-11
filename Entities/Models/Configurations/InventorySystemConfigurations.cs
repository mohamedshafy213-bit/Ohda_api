using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Entities.Models.Configurations;

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => new { p.BranchId, p.Barcode }).IsUnique();
        builder.HasIndex(p => new { p.BranchId, p.SKU }).IsUnique();
        builder.HasIndex(p => p.BranchId);

        builder.Property(p => p.Name).IsRequired().HasMaxLength(200);
        builder.Property(p => p.SKU).IsRequired().HasMaxLength(100);
        builder.Property(p => p.Barcode).IsRequired().HasMaxLength(100);

        builder.Property(p => p.UnitPrice).HasPrecision(18, 2);
        builder.Property(p => p.PurchasePrice).HasPrecision(18, 2);
        builder.Property(p => p.AssetValue).HasPrecision(18, 2);
        builder.Property(p => p.Unit).HasMaxLength(50).HasDefaultValue("قطعة");
        builder.Property(p => p.CurrentQuantity).HasPrecision(18, 2).HasDefaultValue(0);
        builder.Property(p => p.MinQuantity).HasPrecision(18, 2).HasDefaultValue(5);

        builder.Ignore(p => p.CostPrice);
        builder.Ignore(p => p.SellingPrice);

        builder.HasOne(p => p.Branch)
            .WithMany()
            .HasForeignKey(p => p.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.Category)
            .WithMany()
            .HasForeignKey(p => p.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.Supplier)
            .WithMany()
            .HasForeignKey(p => p.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => p.CategoryId);
        builder.HasIndex(p => p.SupplierId);
    }
}

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).HasColumnName("id");
        builder.HasIndex(u => u.Username).IsUnique();
        builder.HasIndex(u => u.Email).IsUnique().HasFilter("email IS NOT NULL");
        builder.HasIndex(u => u.BranchId);

        builder.Property(u => u.Username).IsRequired().HasMaxLength(100);
        builder.Property(u => u.Email).IsRequired(false).HasMaxLength(150);
        builder.Property(u => u.PasswordHash).IsRequired();

        builder.HasOne(u => u.Branch)
            .WithMany()
            .HasForeignKey(u => u.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(u => u.UserGroup)
            .WithMany(g => g.Users)
            .HasForeignKey(u => u.UserGroupId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class InventoryConfiguration : IEntityTypeConfiguration<Inventory>
{
    public void Configure(EntityTypeBuilder<Inventory> builder)
    {
        builder.HasKey(i => i.Id);
        builder.HasIndex(i => i.ProductId);
        builder.HasIndex(i => i.BranchId);
        builder.HasIndex(i => i.IsDeleted);
        builder.HasIndex(i => new { i.BranchId, i.ProductId });

        builder.HasOne(i => i.Branch)
            .WithMany()
            .HasForeignKey(i => i.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.Product)
            .WithMany()
            .HasForeignKey(i => i.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.HasKey(o => o.Id);
        builder.Property(o => o.TotalAmount).HasPrecision(18, 2);

        builder.HasOne(o => o.Branch)
            .WithMany()
            .HasForeignKey(o => o.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(o => o.User)
            .WithMany()
            .HasForeignKey(o => o.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(o => o.OrderDetails)
            .WithOne(d => d.Order)
            .HasForeignKey(d => d.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class OrderDetailConfiguration : IEntityTypeConfiguration<OrderDetail>
{
    public void Configure(EntityTypeBuilder<OrderDetail> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.UnitPrice).HasPrecision(18, 2);

        builder.HasOne(d => d.Branch)
            .WithMany()
            .HasForeignKey(d => d.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(d => d.Product)
            .WithMany()
            .HasForeignKey(d => d.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ProductExitRequestConfiguration : IEntityTypeConfiguration<ProductExitRequest>
{
    public void Configure(EntityTypeBuilder<ProductExitRequest> builder)
    {
        builder.HasKey(r => r.Id);

        builder.Property(r => r.RecipientName).IsRequired().HasMaxLength(150);
        builder.Property(r => r.Purpose).HasMaxLength(500);

        builder.HasOne(r => r.Branch)
            .WithMany()
            .HasForeignKey(r => r.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.RequestedByUser)
            .WithMany()
            .HasForeignKey(r => r.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Supervisor)
            .WithMany()
            .HasForeignKey(r => r.SupervisorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Manager)
            .WithMany()
            .HasForeignKey(r => r.ManagerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => r.DepartmentId);
        builder.HasIndex(r => r.Status);
        builder.HasIndex(r => r.InsertDate);
    }
}

public class ProductExitRequestItemConfiguration : IEntityTypeConfiguration<ProductExitRequestItem>
{
    public void Configure(EntityTypeBuilder<ProductExitRequestItem> builder)
    {
        builder.HasKey(i => i.Id);
        
        builder.HasOne(i => i.Branch)
            .WithMany()
            .HasForeignKey(i => i.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.ProductExitRequest)
            .WithMany(r => r.Items)
            .HasForeignKey(i => i.ProductExitRequestId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(i => i.Product)
            .WithMany()
            .HasForeignKey(i => i.ProductId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => i.ProductExitRequestId);
        builder.HasIndex(i => i.ProductId);
    }
}

public class ProductEntryRequestConfiguration : IEntityTypeConfiguration<ProductEntryRequest>
{
    public void Configure(EntityTypeBuilder<ProductEntryRequest> builder)
    {
        builder.HasKey(r => r.Id);

        builder.Property(r => r.FromSource).IsRequired().HasMaxLength(200);
        builder.Property(r => r.InvoiceNumber).HasMaxLength(100);
        builder.Property(r => r.Notes).HasMaxLength(500);

        builder.HasOne(r => r.Branch)
            .WithMany()
            .HasForeignKey(r => r.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.ReceivedByUser)
            .WithMany()
            .HasForeignKey(r => r.ReceivedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Supervisor)
            .WithMany()
            .HasForeignKey(r => r.SupervisorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Manager)
            .WithMany()
            .HasForeignKey(r => r.ManagerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => r.DepartmentId);
        builder.HasIndex(r => r.Status);
        builder.HasIndex(r => r.InsertDate);
    }
}

public class ProductEntryRequestItemConfiguration : IEntityTypeConfiguration<ProductEntryRequestItem>
{
    public void Configure(EntityTypeBuilder<ProductEntryRequestItem> builder)
    {
        builder.HasKey(i => i.Id);

        builder.HasOne(i => i.Branch)
            .WithMany()
            .HasForeignKey(i => i.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.ProductEntryRequest)
            .WithMany(r => r.Items)
            .HasForeignKey(i => i.ProductEntryRequestId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(i => i.Product)
            .WithMany()
            .HasForeignKey(i => i.ProductId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.ProductState)
            .WithMany()
            .HasForeignKey(i => i.ProductStateId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => i.ProductEntryRequestId);
        builder.HasIndex(i => i.ProductId);
        builder.HasIndex(i => i.ProductStateId);
    }
}

public class UserPagePermissionConfiguration : IEntityTypeConfiguration<UserPagePermission>
{
    public void Configure(EntityTypeBuilder<UserPagePermission> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.UserId);
        builder.HasIndex(p => p.PageId);
        builder.HasIndex(p => p.BranchId);
        builder.HasIndex(p => p.IsDeleted);
        builder.HasIndex(p => new { p.UserId, p.PageId, p.IsDeleted });

        builder.HasOne(p => p.Branch)
            .WithMany()
            .HasForeignKey(p => p.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.User)
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.Page)
            .WithMany()
            .HasForeignKey(p => p.PageId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(p => p.GrantedByUser)
            .WithMany()
            .HasForeignKey(p => p.GrantedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasKey(n => n.Id);
        builder.HasIndex(n => n.UserId);
        builder.HasIndex(n => n.BranchId);
        builder.HasIndex(n => n.IsRead);
        builder.HasIndex(n => n.IsDeleted);
        builder.HasIndex(n => new { n.UserId, n.IsRead, n.IsDeleted });

        builder.Property(n => n.Title).IsRequired().HasMaxLength(200);
        builder.Property(n => n.Message).IsRequired().HasMaxLength(1000);

        builder.HasOne(n => n.Branch)
            .WithMany()
            .HasForeignKey(n => n.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(n => n.User)
            .WithMany()
            .HasForeignKey(n => n.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class UserGroupConfiguration : IEntityTypeConfiguration<UserGroup>
{
    public void Configure(EntityTypeBuilder<UserGroup> builder)
    {
        builder.HasKey(g => g.Id);
        builder.HasIndex(g => g.BranchId);
        builder.HasIndex(g => g.IsDeleted);

        builder.Property(g => g.Name).IsRequired().HasMaxLength(100);
        builder.Property(g => g.Description).HasMaxLength(250);

        builder.HasOne(g => g.Branch)
            .WithMany()
            .HasForeignKey(g => g.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class GroupPagePermissionConfiguration : IEntityTypeConfiguration<GroupPagePermission>
{
    public void Configure(EntityTypeBuilder<GroupPagePermission> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.UserGroupId);
        builder.HasIndex(p => p.PageId);
        builder.HasIndex(p => p.BranchId);
        builder.HasIndex(p => p.IsDeleted);

        builder.HasOne(p => p.Branch)
            .WithMany()
            .HasForeignKey(p => p.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.UserGroup)
            .WithMany(g => g.GroupPagePermissions)
            .HasForeignKey(p => p.UserGroupId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(p => p.Page)
            .WithMany()
            .HasForeignKey(p => p.PageId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(p => p.GrantedByUser)
            .WithMany()
            .HasForeignKey(p => p.GrantedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ProductItemConfiguration : IEntityTypeConfiguration<ProductItem>
{
    public void Configure(EntityTypeBuilder<ProductItem> builder)
    {
        builder.HasKey(pi => pi.Id);
        builder.HasIndex(pi => new { pi.BranchId, pi.SerialNumber }).IsUnique();
        builder.HasIndex(pi => pi.BranchId);

        builder.Property(pi => pi.SerialNumber).IsRequired().HasMaxLength(100);
        builder.Property(pi => pi.QRCode).IsRequired().HasMaxLength(500);

        builder.HasOne(pi => pi.Branch)
            .WithMany()
            .HasForeignKey(pi => pi.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(pi => pi.Product)
            .WithMany()
            .HasForeignKey(pi => pi.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(pi => pi.ProductExitRequest)
            .WithMany()
            .HasForeignKey(pi => pi.ProductExitRequestId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(pi => pi.ProductId);
        builder.HasIndex(pi => pi.Status);
        builder.HasIndex(pi => new { pi.ProductId, pi.Status });
        builder.HasIndex(pi => pi.ProductExitRequestId);
        builder.HasIndex(pi => pi.BinId);
        builder.HasIndex(pi => pi.IsDeleted);
    }
}

public class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.HasKey(d => d.Id);
        builder.HasIndex(d => d.BranchId);
        builder.HasIndex(d => d.IsDeleted);

        builder.HasOne(d => d.Branch)
            .WithMany()
            .HasForeignKey(d => d.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class WarehouseBinConfiguration : IEntityTypeConfiguration<WarehouseBin>
{
    public void Configure(EntityTypeBuilder<WarehouseBin> builder)
    {
        builder.HasKey(w => w.Id);
        builder.HasIndex(w => w.BranchId);
        builder.HasIndex(w => w.DepartmentId);
        builder.HasIndex(w => w.IsDeleted);

        builder.HasOne(w => w.Branch)
            .WithMany()
            .HasForeignKey(w => w.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(w => w.Department)
            .WithMany()
            .HasForeignKey(w => w.DepartmentId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => c.BranchId);
        builder.HasIndex(c => c.IsDeleted);

        builder.HasOne(c => c.Branch)
            .WithMany()
            .HasForeignKey(c => c.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ProductStateConfiguration : IEntityTypeConfiguration<ProductState>
{
    public void Configure(EntityTypeBuilder<ProductState> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.BranchId);
        builder.HasIndex(s => s.IsDeleted);

        builder.HasOne(s => s.Branch)
            .WithMany()
            .HasForeignKey(s => s.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.BranchId);
        builder.HasIndex(s => s.IsDeleted);

        builder.Property(s => s.CurrentBalance).HasPrecision(18, 2);
        builder.Property(s => s.TaxNumber).HasMaxLength(50);
        builder.Property(s => s.Address).HasMaxLength(250);
        builder.Property(s => s.Notes).HasMaxLength(500);

        builder.HasOne(s => s.Branch)
            .WithMany()
            .HasForeignKey(s => s.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}


public class UntrackedItemConfiguration : IEntityTypeConfiguration<UntrackedItem>
{
    public void Configure(EntityTypeBuilder<UntrackedItem> builder)
    {
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Name).IsRequired().HasMaxLength(200);
        builder.HasIndex(u => u.BranchId);
        builder.HasIndex(u => u.IsDeleted);

        builder.HasOne(u => u.Branch)
            .WithMany()
            .HasForeignKey(u => u.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class PackageConfiguration : IEntityTypeConfiguration<Package>
{
    public void Configure(EntityTypeBuilder<Package> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Name).IsRequired().HasMaxLength(200);
        builder.HasIndex(p => p.BranchId);
        builder.HasIndex(p => p.IsDeleted);

        builder.HasOne(p => p.Branch)
            .WithMany()
            .HasForeignKey(p => p.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(p => p.Items)
            .WithOne(pi => pi.Package)
            .HasForeignKey(pi => pi.PackageId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PackageItemConfiguration : IEntityTypeConfiguration<PackageItem>
{
    public void Configure(EntityTypeBuilder<PackageItem> builder)
    {
        builder.HasKey(pi => pi.Id);
        builder.HasIndex(pi => pi.PackageId);
        builder.HasIndex(pi => pi.CategoryId);
        builder.HasIndex(pi => pi.TrackedProductId);
        builder.HasIndex(pi => pi.UntrackedItemId);
        builder.HasIndex(pi => pi.BranchId);
        builder.HasIndex(pi => pi.IsDeleted);

        builder.HasOne(pi => pi.Branch)
            .WithMany()
            .HasForeignKey(pi => pi.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(pi => pi.Package)
            .WithMany(p => p.Items)
            .HasForeignKey(pi => pi.PackageId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(pi => pi.Category)
            .WithMany()
            .HasForeignKey(pi => pi.CategoryId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(pi => pi.TrackedProduct)
            .WithMany()
            .HasForeignKey(pi => pi.TrackedProductId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(pi => pi.UntrackedItem)
            .WithMany()
            .HasForeignKey(pi => pi.UntrackedItemId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.BranchId);
        builder.HasIndex(s => s.ProductId);
        builder.HasIndex(s => s.MovementDate);

        builder.Property(s => s.Quantity).HasPrecision(18, 2);
        builder.Property(s => s.QuantityBefore).HasPrecision(18, 2);
        builder.Property(s => s.QuantityAfter).HasPrecision(18, 2);
        builder.Property(s => s.UnitPrice).HasPrecision(18, 2);
        builder.Property(s => s.CostPrice).HasPrecision(18, 2);
        builder.Property(s => s.Reference).HasMaxLength(200);
        builder.Property(s => s.Notes).HasMaxLength(500);

        builder.HasOne(s => s.Product)
            .WithMany()
            .HasForeignKey(s => s.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.Branch)
            .WithMany()
            .HasForeignKey(s => s.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class WorkshopServiceConfiguration : IEntityTypeConfiguration<WorkshopService>
{
    public void Configure(EntityTypeBuilder<WorkshopService> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.BranchId);
        builder.HasIndex(s => s.Category);

        builder.Property(s => s.Name).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Category).IsRequired().HasMaxLength(100);
        builder.Property(s => s.Price).HasPrecision(18, 2);
        builder.Property(s => s.Description).HasMaxLength(500);
        builder.Property(s => s.RepeatIntervalMonths);
        builder.Property(s => s.RepeatIntervalKm);

        builder.HasMany(s => s.ConsumedProducts)
            .WithOne(c => c.WorkshopService)
            .HasForeignKey(c => c.WorkshopServiceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class WorkshopServiceConsumptionConfiguration : IEntityTypeConfiguration<WorkshopServiceConsumption>
{
    public void Configure(EntityTypeBuilder<WorkshopServiceConsumption> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => c.WorkshopServiceId);
        builder.HasIndex(c => c.ProductId);

        builder.Property(c => c.Quantity).HasPrecision(18, 2);
        builder.Property(c => c.Notes).HasMaxLength(200);

        builder.HasOne(c => c.Product)
            .WithMany()
            .HasForeignKey(c => c.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class JobCardConfiguration : IEntityTypeConfiguration<JobCard>
{
    public void Configure(EntityTypeBuilder<JobCard> builder)
    {
        builder.HasKey(j => j.Id);
        builder.HasIndex(j => new { j.BranchId, j.JobNumber }).IsUnique();
        builder.HasIndex(j => j.BranchId);
        builder.HasIndex(j => j.Status);
        builder.HasIndex(j => j.CarPlate);
        builder.HasIndex(j => j.VehicleId);

        builder.Property(j => j.JobNumber).IsRequired().HasMaxLength(50);
        builder.Property(j => j.CustomerName).IsRequired().HasMaxLength(150);
        builder.Property(j => j.CustomerPhone).HasMaxLength(50);
        builder.Property(j => j.CarPlate).IsRequired().HasMaxLength(50);
        builder.Property(j => j.CarModel).HasMaxLength(100);
        builder.Property(j => j.SubTotal).HasPrecision(18, 2);
        builder.Property(j => j.Discount).HasPrecision(18, 2);
        builder.Property(j => j.Tax).HasPrecision(18, 2);
        builder.Property(j => j.TotalAmount).HasPrecision(18, 2);
        builder.Property(j => j.RemainingBalance).HasPrecision(18, 2);

        builder.HasMany(j => j.Services)
            .WithOne(s => s.JobCard)
            .HasForeignKey(s => s.JobCardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(j => j.Products)
            .WithOne(p => p.JobCard)
            .HasForeignKey(p => p.JobCardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(j => j.Payments)
            .WithOne(p => p.JobCard)
            .HasForeignKey(p => p.JobCardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(j => j.Vehicle)
            .WithMany(v => v.JobCards)
            .HasForeignKey(j => j.VehicleId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class JobCardServiceConfiguration : IEntityTypeConfiguration<JobCardService>
{
    public void Configure(EntityTypeBuilder<JobCardService> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.JobCardId);

        builder.Property(s => s.ServiceName).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Category).HasMaxLength(100);
        builder.Property(s => s.Price).HasPrecision(18, 2);
        builder.Property(s => s.Notes).HasMaxLength(300);

        builder.HasOne(s => s.WorkshopService)
            .WithMany()
            .HasForeignKey(s => s.WorkshopServiceId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class JobCardProductConfiguration : IEntityTypeConfiguration<JobCardProduct>
{
    public void Configure(EntityTypeBuilder<JobCardProduct> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.JobCardId);
        builder.HasIndex(p => p.ProductId);

        builder.Property(p => p.ProductName).IsRequired().HasMaxLength(200);
        builder.Property(p => p.ProductSKU).HasMaxLength(100);
        builder.Property(p => p.Unit).HasMaxLength(50);
        builder.Property(p => p.Quantity).HasPrecision(18, 2);
        builder.Property(p => p.UnitPrice).HasPrecision(18, 2);
        builder.Property(p => p.CostPrice).HasPrecision(18, 2);
        builder.Property(p => p.TotalPrice).HasPrecision(18, 2);
        builder.Property(p => p.Notes).HasMaxLength(300);

        builder.HasOne(p => p.Product)
            .WithMany()
            .HasForeignKey(p => p.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class JobCardPaymentConfiguration : IEntityTypeConfiguration<JobCardPayment>
{
    public void Configure(EntityTypeBuilder<JobCardPayment> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.JobCardId);
        builder.HasIndex(p => p.PaymentDate);

        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Reference).HasMaxLength(100);
        builder.Property(p => p.Notes).HasMaxLength(300);
    }
}

public class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => e.BranchId);
        builder.HasIndex(e => e.ExpenseType);
        builder.HasIndex(e => e.ExpenseDate);

        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.PurchasedQuantity).HasPrecision(18, 2);
        builder.Property(e => e.UnitCost).HasPrecision(18, 2);
        builder.Property(e => e.SupplierName).HasMaxLength(150);
        builder.Property(e => e.InvoiceNumber).HasMaxLength(100);
        builder.Property(e => e.Notes).HasMaxLength(500);
        builder.Property(e => e.ReceiptAttachmentPath).HasMaxLength(500);

        builder.HasOne(e => e.Supplier)
            .WithMany()
            .HasForeignKey(e => e.SupplierId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(e => e.Product)
            .WithMany()
            .HasForeignKey(e => e.ProductId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => e.BranchId);
        builder.HasIndex(e => e.IsActive);

        builder.Property(e => e.Name).IsRequired().HasMaxLength(150);
        builder.Property(e => e.Phone).HasMaxLength(50);
        builder.Property(e => e.JobTitle).IsRequired().HasMaxLength(100);
        builder.Property(e => e.NationalId).HasMaxLength(50);
        builder.Property(e => e.BaseSalary).HasPrecision(18, 2);
        builder.Property(e => e.CommissionRate).HasPrecision(5, 2);
        builder.Property(e => e.Notes).HasMaxLength(500);

        builder.HasMany(e => e.Attendances)
            .WithOne(a => a.Employee)
            .HasForeignKey(a => a.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(e => e.Payrolls)
            .WithOne(p => p.Employee)
            .HasForeignKey(p => p.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class EmployeeAttendanceConfiguration : IEntityTypeConfiguration<EmployeeAttendance>
{
    public void Configure(EntityTypeBuilder<EmployeeAttendance> builder)
    {
        builder.HasKey(a => a.Id);
        builder.HasIndex(a => a.EmployeeId);
        builder.HasIndex(a => a.AttendanceDate);

        builder.Property(a => a.CheckInTime).HasMaxLength(20);
        builder.Property(a => a.CheckOutTime).HasMaxLength(20);
        builder.Property(a => a.Notes).HasMaxLength(300);
        builder.Property(a => a.WorkedHours).HasPrecision(5, 2);
        builder.Property(a => a.OvertimeHours).HasPrecision(5, 2);
        builder.Property(a => a.EnteredBy).HasMaxLength(100);
    }
}

public class EmployeeLeaveRequestConfiguration : IEntityTypeConfiguration<EmployeeLeaveRequest>
{
    public void Configure(EntityTypeBuilder<EmployeeLeaveRequest> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.BranchId, x.EmployeeId, x.FromDate, x.ToDate });
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Property(x => x.DecidedBy).HasMaxLength(100);
        builder.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PayrollConfiguration : IEntityTypeConfiguration<Payroll>
{
    public void Configure(EntityTypeBuilder<Payroll> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.EmployeeId);
        builder.HasIndex(p => new { p.EmployeeId, p.Month, p.Year });

        builder.Property(p => p.BaseSalary).HasPrecision(18, 2);
        builder.Property(p => p.BonusAmount).HasPrecision(18, 2);
        builder.Property(p => p.CommissionAmount).HasPrecision(18, 2);
        builder.Property(p => p.DeductionsAmount).HasPrecision(18, 2);
        builder.Property(p => p.AdvancesAmount).HasPrecision(18, 2);
        builder.Property(p => p.NetSalary).HasPrecision(18, 2);
        builder.Property(p => p.PaidAmount).HasPrecision(18, 2);
        builder.Property(p => p.Notes).HasMaxLength(500);

        builder.HasOne(p => p.Expense)
            .WithMany()
            .HasForeignKey(p => p.ExpenseId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class EmployeeLoanConfiguration : IEntityTypeConfiguration<EmployeeLoan>
{
    public void Configure(EntityTypeBuilder<EmployeeLoan> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.BranchId, x.EmployeeId, x.Status });
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.RemainingBalance).HasPrecision(18, 2);
        builder.Property(x => x.MonthlyInstallment).HasPrecision(18, 2);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Installments).WithOne(x => x.Loan).HasForeignKey(x => x.EmployeeLoanId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class EmployeeLoanInstallmentConfiguration : IEntityTypeConfiguration<EmployeeLoanInstallment>
{
    public void Configure(EntityTypeBuilder<EmployeeLoanInstallment> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.BranchId, x.EmployeeLoanId, x.InstallmentDate });
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.Type).HasMaxLength(30).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(500);
    }
}

public class FinancialAccountConfiguration : IEntityTypeConfiguration<FinancialAccount>
{
    public void Configure(EntityTypeBuilder<FinancialAccount> builder)
    {
        builder.HasKey(a => a.Id);
        builder.HasIndex(a => a.BranchId);
        builder.HasIndex(a => a.AccountType);

        builder.Property(a => a.Name).IsRequired().HasMaxLength(150);
        builder.Property(a => a.AccountNumber).HasMaxLength(100);
        builder.Property(a => a.CurrentBalance).HasPrecision(18, 2);
        builder.Property(a => a.Notes).HasMaxLength(500);

        builder.HasMany(a => a.Transactions)
            .WithOne(t => t.Account)
            .HasForeignKey(t => t.AccountId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class FinancialTransactionConfiguration : IEntityTypeConfiguration<FinancialTransaction>
{
    public void Configure(EntityTypeBuilder<FinancialTransaction> builder)
    {
        builder.HasKey(t => t.Id);
        builder.HasIndex(t => t.AccountId);
        builder.HasIndex(t => t.TransactionDate);
        builder.HasIndex(t => t.TransactionType);

        builder.Property(t => t.Amount).HasPrecision(18, 2);
        builder.Property(t => t.BalanceBefore).HasPrecision(18, 2);
        builder.Property(t => t.BalanceAfter).HasPrecision(18, 2);
        builder.Property(t => t.Reference).IsRequired().HasMaxLength(200);
        builder.Property(t => t.Notes).HasMaxLength(500);
        builder.Property(t => t.UserName).HasMaxLength(100);

        builder.HasOne(t => t.JobCard)
            .WithMany()
            .HasForeignKey(t => t.JobCardId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(t => t.Expense)
            .WithMany()
            .HasForeignKey(t => t.ExpenseId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class DailyClosingConfiguration : IEntityTypeConfiguration<DailyClosing>
{
    public void Configure(EntityTypeBuilder<DailyClosing> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => c.AccountId);
        builder.HasIndex(c => c.ClosingDate);
        builder.HasIndex(c => new { c.BranchId, c.ClosingDate });
        builder.HasIndex(c => new { c.BranchId, c.Status });

        builder.Property(c => c.OpeningBalance).HasPrecision(18, 2);
        builder.Property(c => c.TotalCashIn).HasPrecision(18, 2);
        builder.Property(c => c.TotalCashOut).HasPrecision(18, 2);
        builder.Property(c => c.ExpectedCash).HasPrecision(18, 2);
        builder.Property(c => c.ActualCash).HasPrecision(18, 2);
        builder.Property(c => c.Difference).HasPrecision(18, 2);
        builder.Property(c => c.Notes).HasMaxLength(500);
        builder.Property(c => c.ClosedByUserName).HasMaxLength(100);
    }
}

public class MonthClosingConfiguration : IEntityTypeConfiguration<MonthClosing>
{
    public void Configure(EntityTypeBuilder<MonthClosing> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => new { c.Month, c.Year });

        builder.Property(c => c.TotalInvoiced).HasPrecision(18, 2);
        builder.Property(c => c.TotalCollected).HasPrecision(18, 2);
        builder.Property(c => c.TotalUnpaid).HasPrecision(18, 2);
        builder.Property(c => c.TotalCashIn).HasPrecision(18, 2);
        builder.Property(c => c.TotalCashOut).HasPrecision(18, 2);
        builder.Property(c => c.TotalPurchases).HasPrecision(18, 2);
        builder.Property(c => c.TotalSupplierReturns).HasPrecision(18, 2);
        builder.Property(c => c.TotalClientReturns).HasPrecision(18, 2);
        builder.Property(c => c.TotalClientReceivables).HasPrecision(18, 2);
        builder.Property(c => c.TotalSupplierPayables).HasPrecision(18, 2);
        builder.Property(c => c.TotalExpenses).HasPrecision(18, 2);
        builder.Property(c => c.NetProfit).HasPrecision(18, 2);
        builder.Property(c => c.EstimatedPartsCost).HasPrecision(18, 2);
        builder.Property(c => c.EstimatedGrossProfit).HasPrecision(18, 2);
        builder.Property(c => c.StockValueAtClosing).HasPrecision(18, 2);
        builder.Property(c => c.ClosedByUserName).HasMaxLength(100);
        builder.Property(c => c.ReopenedByUserName).HasMaxLength(100);
        builder.Property(c => c.Notes).HasMaxLength(500);
    }

    public sealed class PeriodConfiguration : IEntityTypeConfiguration<Period>
    {
        public void Configure(EntityTypeBuilder<Period> builder)
        {
            builder.HasKey(period => period.Id);
            builder.HasIndex(period => new { period.BranchId, period.Year, period.Month }).IsUnique();
            builder.HasIndex(period => new { period.BranchId, period.Status });
            builder.HasIndex(period => new { period.BranchId, period.StartDate, period.EndDate });
        }
    }
}

public class ClientConfiguration : IEntityTypeConfiguration<Client>
{
    public void Configure(EntityTypeBuilder<Client> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => c.BranchId);
        builder.HasIndex(c => c.Phone);
        builder.HasIndex(c => c.SecondPhone);

        builder.Property(c => c.Name).IsRequired().HasMaxLength(150);
        builder.Property(c => c.Phone).IsRequired().HasMaxLength(50);
        builder.Property(c => c.SecondPhone).HasMaxLength(50);
        builder.Property(c => c.Email).HasMaxLength(100);
        builder.Property(c => c.NationalId).HasMaxLength(50);
        builder.Property(c => c.CarPlate).HasMaxLength(50);
        builder.Property(c => c.CarModel).HasMaxLength(100);
        builder.Property(c => c.Address).HasMaxLength(250);
        builder.Property(c => c.Notes).HasMaxLength(500);
        builder.Property(c => c.CreditLimit).HasPrecision(18, 2);
        builder.Property(c => c.PreferredContactMethod).HasMaxLength(50);
        builder.Property(c => c.CurrentBalance).HasPrecision(18, 2);

        builder.HasOne(c => c.SourceLookup)
            .WithMany()
            .HasForeignKey(c => c.SourceLookupId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(c => c.Vehicles)
            .WithOne(v => v.Client)
            .HasForeignKey(v => v.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(c => c.Tags)
            .WithOne(t => t.Client)
            .HasForeignKey(t => t.ClientId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.HasKey(v => v.Id);
        builder.HasIndex(v => v.ClientId);
        builder.HasIndex(v => v.PlateNumber);
        builder.HasIndex(v => new { v.BranchId, v.PlateNumber });

        builder.Property(v => v.PlateNumber).IsRequired().HasMaxLength(50);
        builder.Property(v => v.Brand).HasMaxLength(100);
        builder.Property(v => v.Model).HasMaxLength(100);
        builder.Property(v => v.Color).HasMaxLength(50);
        builder.Property(v => v.VIN).HasMaxLength(100);
        builder.Property(v => v.FuelType).HasMaxLength(50);
        builder.Property(v => v.Notes).HasMaxLength(500);

        builder.HasOne(v => v.BrandLookup)
            .WithMany()
            .HasForeignKey(v => v.BrandLookupId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(v => v.ColorLookup)
            .WithMany()
            .HasForeignKey(v => v.ColorLookupId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(v => v.FuelTypeLookup)
            .WithMany()
            .HasForeignKey(v => v.FuelTypeLookupId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class ClientTagConfiguration : IEntityTypeConfiguration<ClientTag>
{
    public void Configure(EntityTypeBuilder<ClientTag> builder)
    {
        builder.HasKey(t => t.Id);
        builder.HasIndex(t => new { t.ClientId, t.TagLookupValueId }).IsUnique();

        builder.HasOne(t => t.TagLookupValue)
            .WithMany()
            .HasForeignKey(t => t.TagLookupValueId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PurchaseConfiguration : IEntityTypeConfiguration<Purchase>
{
    public void Configure(EntityTypeBuilder<Purchase> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.BranchId);
        builder.HasIndex(p => p.SupplierId);
        builder.HasIndex(p => p.PurchaseDate);

        builder.Property(p => p.InvoiceNumber).IsRequired().HasMaxLength(100);
        builder.Property(p => p.SubTotal).HasPrecision(18, 2);
        builder.Property(p => p.Tax).HasPrecision(18, 2);
        builder.Property(p => p.TotalAmount).HasPrecision(18, 2);
        builder.Property(p => p.PaidAmount).HasPrecision(18, 2);
        builder.Property(p => p.RemainingBalance).HasPrecision(18, 2);
        builder.Property(p => p.InvoiceImageUrl).HasMaxLength(500);
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.Property(p => p.CreatedByUserName).HasMaxLength(100);

        builder.HasOne(p => p.Supplier)
            .WithMany()
            .HasForeignKey(p => p.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.FinancialAccount)
            .WithMany()
            .HasForeignKey(p => p.FinancialAccountId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(p => p.Items)
            .WithOne(i => i.Purchase)
            .HasForeignKey(i => i.PurchaseId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PurchaseItemConfiguration : IEntityTypeConfiguration<PurchaseItem>
{
    public void Configure(EntityTypeBuilder<PurchaseItem> builder)
    {
        builder.HasKey(i => i.Id);
        builder.HasIndex(i => i.PurchaseId);
        builder.HasIndex(i => i.ProductId);

        builder.Property(i => i.Quantity).HasPrecision(18, 2);
        builder.Property(i => i.UnitCost).HasPrecision(18, 2);
        builder.Property(i => i.TotalCost).HasPrecision(18, 2);
        builder.Property(i => i.Notes).HasMaxLength(300);

        builder.HasOne(i => i.Product)
            .WithMany()
            .HasForeignKey(i => i.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.Batch)
            .WithOne(b => b.PurchaseItem)
            .HasForeignKey<PurchaseItem>(i => i.BatchId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class SupplierPaymentConfiguration : IEntityTypeConfiguration<SupplierPayment>
{
    public void Configure(EntityTypeBuilder<SupplierPayment> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.SupplierId);
        builder.HasIndex(p => p.PaymentDate);

        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Reference).HasMaxLength(100);
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.Property(p => p.CreatedByUserName).HasMaxLength(100);

        builder.HasOne(p => p.Supplier)
            .WithMany()
            .HasForeignKey(p => p.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.FinancialAccount)
            .WithMany()
            .HasForeignKey(p => p.FinancialAccountId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class ClientPaymentConfiguration : IEntityTypeConfiguration<ClientPayment>
{
    public void Configure(EntityTypeBuilder<ClientPayment> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.ClientId);
        builder.HasIndex(p => p.PaymentDate);

        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Reference).HasMaxLength(100);
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.Property(p => p.CreatedByUserName).HasMaxLength(100);

        builder.HasOne(p => p.Client)
            .WithMany()
            .HasForeignKey(p => p.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.JobCard)
            .WithMany()
            .HasForeignKey(p => p.JobCardId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(p => p.FinancialAccount)
            .WithMany()
            .HasForeignKey(p => p.FinancialAccountId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class ProductReturnConfiguration : IEntityTypeConfiguration<ProductReturn>
{
    public void Configure(EntityTypeBuilder<ProductReturn> builder)
    {
        builder.HasKey(r => r.Id);
        builder.HasIndex(r => r.BranchId);
        builder.HasIndex(r => r.ReturnType);
        builder.HasIndex(r => r.ReturnDate);

        builder.Property(r => r.ReturnNumber).IsRequired().HasMaxLength(100);
        builder.Property(r => r.TotalAmount).HasPrecision(18, 2);
        builder.Property(r => r.TotalCostValue).HasPrecision(18, 2);
        builder.Property(r => r.Reason).HasMaxLength(300);
        builder.Property(r => r.Notes).HasMaxLength(500);
        builder.Property(r => r.CreatedByUserName).HasMaxLength(100);

        builder.HasOne(r => r.Supplier)
            .WithMany()
            .HasForeignKey(r => r.SupplierId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(r => r.Client)
            .WithMany()
            .HasForeignKey(r => r.ClientId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(r => r.OriginalPurchase)
            .WithMany()
            .HasForeignKey(r => r.OriginalPurchaseId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(r => r.OriginalJobCard)
            .WithMany()
            .HasForeignKey(r => r.OriginalJobCardId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(r => r.FinancialAccount)
            .WithMany()
            .HasForeignKey(r => r.FinancialAccountId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(r => r.Items)
            .WithOne(i => i.ProductReturn)
            .HasForeignKey(i => i.ProductReturnId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ProductReturnItemConfiguration : IEntityTypeConfiguration<ProductReturnItem>
{
    public void Configure(EntityTypeBuilder<ProductReturnItem> builder)
    {
        builder.HasKey(i => i.Id);
        builder.HasIndex(i => i.ProductReturnId);
        builder.HasIndex(i => i.ProductId);

        builder.Property(i => i.Quantity).HasPrecision(18, 2);
        builder.Property(i => i.UnitPrice).HasPrecision(18, 2);
        builder.Property(i => i.CostPrice).HasPrecision(18, 2);
        builder.Property(i => i.TotalPrice).HasPrecision(18, 2);
        builder.Property(i => i.Notes).HasMaxLength(300);

        builder.HasOne(i => i.Product)
            .WithMany()
            .HasForeignKey(i => i.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class LookupTypeConfiguration : IEntityTypeConfiguration<LookupType>
{
    public void Configure(EntityTypeBuilder<LookupType> builder)
    {
        builder.HasKey(t => t.Id);
        builder.HasIndex(t => new { t.BranchId, t.Code }).IsUnique();

        builder.Property(t => t.Code).IsRequired().HasMaxLength(100);
        builder.Property(t => t.NameAr).IsRequired().HasMaxLength(150);
        builder.Property(t => t.NameEn).IsRequired().HasMaxLength(150);
        builder.Property(t => t.Description).HasMaxLength(300);

        builder.HasMany(t => t.Values)
            .WithOne(v => v.LookupType)
            .HasForeignKey(v => v.LookupTypeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class LookupValueConfiguration : IEntityTypeConfiguration<LookupValue>
{
    public void Configure(EntityTypeBuilder<LookupValue> builder)
    {
        builder.HasKey(v => v.Id);
        builder.HasIndex(v => new { v.LookupTypeId, v.Value });
        builder.HasIndex(v => v.SortOrder);
        builder.HasIndex(v => v.IsActive);

        builder.Property(v => v.Value).IsRequired().HasMaxLength(100);
        builder.Property(v => v.LabelAr).IsRequired().HasMaxLength(150);
        builder.Property(v => v.LabelEn).HasMaxLength(150);
        builder.Property(v => v.ColorCode).HasMaxLength(20);
    }
}

public class EstimateConfiguration : IEntityTypeConfiguration<Estimate>
{
    public void Configure(EntityTypeBuilder<Estimate> builder)
    {
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.BranchId, e.EstimateNumber }).IsUnique();
        builder.HasIndex(e => e.BranchId);
        builder.HasIndex(e => e.ClientId);
        builder.HasIndex(e => e.VehicleId);
        builder.HasIndex(e => e.Status);

        builder.Property(e => e.EstimateNumber).IsRequired().HasMaxLength(50);
        builder.Property(e => e.SubTotal).HasPrecision(18, 2);
        builder.Property(e => e.Discount).HasPrecision(18, 2);
        builder.Property(e => e.Tax).HasPrecision(18, 2);
        builder.Property(e => e.TotalAmount).HasPrecision(18, 2);
        builder.Property(e => e.Notes).HasMaxLength(500);
        builder.Property(e => e.RejectReason).HasMaxLength(500);
        builder.Property(e => e.UserName).HasMaxLength(100);

        builder.HasOne(e => e.Client)
            .WithMany()
            .HasForeignKey(e => e.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Vehicle)
            .WithMany()
            .HasForeignKey(e => e.VehicleId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(e => e.ConvertedToJobCard)
            .WithMany()
            .HasForeignKey(e => e.ConvertedToJobCardId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(e => e.Services)
            .WithOne(s => s.Estimate)
            .HasForeignKey(s => s.EstimateId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(e => e.Products)
            .WithOne(p => p.Estimate)
            .HasForeignKey(p => p.EstimateId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class EstimateServiceConfiguration : IEntityTypeConfiguration<EstimateService>
{
    public void Configure(EntityTypeBuilder<EstimateService> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.EstimateId);

        builder.Property(s => s.ServiceName).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Category).HasMaxLength(100);
        builder.Property(s => s.Price).HasPrecision(18, 2);
        builder.Property(s => s.Notes).HasMaxLength(300);

        builder.HasOne(s => s.WorkshopService)
            .WithMany()
            .HasForeignKey(s => s.WorkshopServiceId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class EstimateProductConfiguration : IEntityTypeConfiguration<EstimateProduct>
{
    public void Configure(EntityTypeBuilder<EstimateProduct> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.EstimateId);
        builder.HasIndex(p => p.ProductId);

        builder.Property(p => p.ProductName).IsRequired().HasMaxLength(200);
        builder.Property(p => p.ProductSKU).HasMaxLength(100);
        builder.Property(p => p.Unit).HasMaxLength(50);
        builder.Property(p => p.Quantity).HasPrecision(18, 2);
        builder.Property(p => p.UnitPrice).HasPrecision(18, 2);
        builder.Property(p => p.CostPrice).HasPrecision(18, 2);
        builder.Property(p => p.TotalPrice).HasPrecision(18, 2);
        builder.Property(p => p.Notes).HasMaxLength(300);

        builder.HasOne(p => p.Product)
            .WithMany()
            .HasForeignKey(p => p.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ServiceReminderConfiguration : IEntityTypeConfiguration<ServiceReminder>
{
    public void Configure(EntityTypeBuilder<ServiceReminder> builder)
    {
        builder.HasKey(r => r.Id);
        builder.HasIndex(r => r.BranchId);
        builder.HasIndex(r => r.VehicleId);
        builder.HasIndex(r => r.ClientId);
        builder.HasIndex(r => r.WorkshopServiceId);
        builder.HasIndex(r => r.DueDate);
        builder.HasIndex(r => r.Status);

        builder.Property(r => r.ContactNotes).HasMaxLength(500);

        builder.HasOne(r => r.Vehicle)
            .WithMany()
            .HasForeignKey(r => r.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(r => r.Client)
            .WithMany()
            .HasForeignKey(r => r.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.WorkshopService)
            .WithMany()
            .HasForeignKey(r => r.WorkshopServiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.SourceJobCard)
            .WithMany()
            .HasForeignKey(r => r.SourceJobCardId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(r => r.ContactOutcomeLookup)
            .WithMany()
            .HasForeignKey(r => r.ContactOutcomeLookupId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class FollowUpTaskConfiguration : IEntityTypeConfiguration<FollowUpTask>
{
    public void Configure(EntityTypeBuilder<FollowUpTask> builder)
    {
        builder.HasKey(t => t.Id);
        builder.HasIndex(t => t.BranchId);
        builder.HasIndex(t => t.ClientId);
        builder.HasIndex(t => t.AssignedUserId);
        builder.HasIndex(t => t.DueDate);
        builder.HasIndex(t => t.Status);

        builder.Property(t => t.Title).IsRequired().HasMaxLength(200);
        builder.Property(t => t.Notes).HasMaxLength(500);

        builder.HasOne(t => t.Client)
            .WithMany()
            .HasForeignKey(t => t.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(t => t.AssignedUser)
            .WithMany()
            .HasForeignKey(t => t.AssignedUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class BayConfiguration : IEntityTypeConfiguration<Bay>
{
    public void Configure(EntityTypeBuilder<Bay> builder)
    {
        builder.HasKey(b => b.Id);
        builder.HasIndex(b => b.BranchId);
        builder.HasIndex(b => b.IsActive);
        builder.Property(b => b.Name).IsRequired().HasMaxLength(150);

        builder.HasOne(b => b.BayTypeLookup)
            .WithMany()
            .HasForeignKey(b => b.BayTypeLookupId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class WorkingHoursConfigConfiguration : IEntityTypeConfiguration<WorkingHoursConfig>
{
    public void Configure(EntityTypeBuilder<WorkingHoursConfig> builder)
    {
        builder.HasKey(w => w.Id);
        builder.HasIndex(w => new { w.BranchId, w.DayOfWeek });
        builder.Property(w => w.DayName).IsRequired().HasMaxLength(50);
    }
}

public class HolidayDateConfiguration : IEntityTypeConfiguration<HolidayDate>
{
    public void Configure(EntityTypeBuilder<HolidayDate> builder)
    {
        builder.HasKey(h => h.Id);
        builder.HasIndex(h => new { h.BranchId, h.HolidayDateValue });
        builder.Property(h => h.Name).IsRequired().HasMaxLength(200);
    }
}

public class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.HasKey(b => b.Id);
        builder.HasIndex(b => b.BranchId);
        builder.HasIndex(b => b.BookingDate);
        builder.HasIndex(b => b.BayId);
        builder.HasIndex(b => b.TechnicianEmployeeId);
        builder.HasIndex(b => b.Status);
        builder.HasIndex(b => new { b.BookingDate, b.BayId, b.Status });
        builder.Property(b => b.BookingNumber).IsRequired().HasMaxLength(100);

        builder.HasOne(b => b.Client)
            .WithMany()
            .HasForeignKey(b => b.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(b => b.Vehicle)
            .WithMany()
            .HasForeignKey(b => b.VehicleId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(b => b.Bay)
            .WithMany(b => b.Bookings)
            .HasForeignKey(b => b.BayId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(b => b.Technician)
            .WithMany()
            .HasForeignKey(b => b.TechnicianEmployeeId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(b => b.ConvertedJobCard)
            .WithMany()
            .HasForeignKey(b => b.ConvertedJobCardId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class BookingServiceConfiguration : IEntityTypeConfiguration<BookingService>
{
    public void Configure(EntityTypeBuilder<BookingService> builder)
    {
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => s.BookingId);
        builder.HasIndex(s => s.WorkshopServiceId);

        builder.HasOne(s => s.Booking)
            .WithMany(b => b.Services)
            .HasForeignKey(s => s.BookingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.WorkshopService)
            .WithMany()
            .HasForeignKey(s => s.WorkshopServiceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class OutboxEventConfiguration : IEntityTypeConfiguration<OutboxEvent>
{
    public void Configure(EntityTypeBuilder<OutboxEvent> builder)
    {
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => e.BranchId);
        builder.HasIndex(e => e.Status);
        builder.HasIndex(e => e.EventType);
        builder.HasIndex(e => new { e.Status, e.InsertDate });
        builder.Property(e => e.EventType).IsRequired().HasMaxLength(100);
        builder.Property(e => e.Status).IsRequired().HasMaxLength(50);
    }
}

public class ProductBatchConfiguration : IEntityTypeConfiguration<ProductBatch>
{
    public void Configure(EntityTypeBuilder<ProductBatch> builder)
    {
        builder.HasKey(b => b.Id);
        builder.HasIndex(b => b.ProductId);
        builder.HasIndex(b => b.BatchCode);
        builder.HasIndex(b => b.ReceivedDate);

        builder.Property(b => b.BatchCode).IsRequired().HasMaxLength(100);
        builder.Property(b => b.CostPerBaseUnit).HasPrecision(18, 2);
        builder.Property(b => b.QuantityReceived).HasPrecision(18, 2);
        builder.Property(b => b.QuantityRemaining).HasPrecision(18, 2);
        builder.Property(b => b.ShelfLocation).HasMaxLength(150);
        builder.Property(b => b.Notes).HasMaxLength(500);

        builder.HasOne(b => b.Product)
            .WithMany(p => p.Batches)
            .HasForeignKey(b => b.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ProductPackageConfiguration : IEntityTypeConfiguration<ProductPackage>
{
    public void Configure(EntityTypeBuilder<ProductPackage> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.ProductId);
        builder.Property(p => p.Name).IsRequired().HasMaxLength(100);
        builder.Property(p => p.Multiplier).HasPrecision(18, 2);
        builder.Property(p => p.SalePrice).HasPrecision(18, 2);
        builder.Property(p => p.Barcode).HasMaxLength(100);

        builder.HasOne(p => p.Product)
            .WithMany(prod => prod.Packages)
            .HasForeignKey(p => p.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}







