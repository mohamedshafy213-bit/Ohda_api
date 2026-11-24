using Contracts.DTOs.Inventory;

namespace Contracts.Interfaces.Services;

public interface IInventoryAllocationService
{
    Task<SalePostingResult> AllocateAndDeductSaleAsync(
        int branchId,
        List<SalePostingItemRequest> items,
        string documentType,
        int documentId,
        string documentNumber,
        string? customerInfo,
        string userName);

    Task<bool> RestoreCustomerReturnAsync(
        int branchId,
        int productId,
        decimal quantity,
        int? originalBatchId,
        int returnDocumentId,
        string returnDocumentNumber,
        string userName);

    Task<bool> DeductSupplierReturnAsync(
        int branchId,
        int productId,
        decimal quantity,
        int? originalBatchId,
        int returnDocumentId,
        string returnDocumentNumber,
        string userName);
}
