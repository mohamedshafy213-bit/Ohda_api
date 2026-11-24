using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class PosInvoiceItem : TenantBaseTable
{
    public int PosInvoiceId { get; set; }
    public PosInvoice? PosInvoice { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public int? PackageId { get; set; }
    public ProductPackage? Package { get; set; }

    public string UnitName { get; set; } = "قطعة";
    public decimal PackageMultiplier { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }

    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; } = 0;
    public decimal Discount { get; set; } = 0;
    public decimal TotalPrice { get; set; }

    public int? AllocatedBatchId { get; set; }
    public ProductBatch? AllocatedBatch { get; set; }
    public string? BatchCode { get; set; }
    public string? ShelfLocation { get; set; }

    public decimal ReturnedQuantity { get; set; } = 0;
}
