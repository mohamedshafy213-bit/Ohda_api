using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class ProductItem : TenantBaseTable
{
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public string SerialNumber { get; set; } = string.Empty;
    public string QRCode { get; set; } = string.Empty;

    public ProductItemStatus Status { get; set; } = ProductItemStatus.InStock;

    // Batch & Document traceability
    public int? BatchId { get; set; }
    public ProductBatch? Batch { get; set; }
    public int? PurchaseItemId { get; set; }
    public int? JobCardProductId { get; set; }
    public int? PosInvoiceItemId { get; set; }
    public int? ClientId { get; set; }
    public DateTime? SaleDate { get; set; }
    public DateTime? WarrantyEndDate { get; set; }

    // Exit details / current custody
    public string? RecipientName { get; set; }
    public string? Place { get; set; } // department or location
    public DateTime? ExitDate { get; set; }
    public int? ProductExitRequestId { get; set; }
    public ProductExitRequest? ProductExitRequest { get; set; }
    public int? BinId { get; set; }
    public WarehouseBin? Bin { get; set; }

    public string? Notes { get; set; }
}
