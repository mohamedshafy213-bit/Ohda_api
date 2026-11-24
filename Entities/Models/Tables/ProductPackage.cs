using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

[Table("product_packages")]
public class ProductPackage : TenantBaseTable
{
    public int ProductId { get; set; }
    public virtual Product? Product { get; set; }

    public string Name { get; set; } = string.Empty;
    public decimal Multiplier { get; set; } = 1;
    public string? Barcode { get; set; }
    public decimal? SalePrice { get; set; }
}
