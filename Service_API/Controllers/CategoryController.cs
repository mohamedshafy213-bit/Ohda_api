using Contracts.DTOs.Category;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.BaseControllers;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class CategoryController : BaseController<Category, CategoryDto, CategoryCreateDto, CategoryUpdateDto>
{
    private readonly RepositoryContext _context;

    public CategoryController(IRepositoryWrapper repositoryWrapper, RepositoryContext context)
    {
        _repository = repositoryWrapper.Categories;
        _context = context;
    }

    [HttpDelete("{id}")]
    public override async Task<IActionResult> Delete([FromRoute] string id)
    {
        if (!int.TryParse(id, out var categoryId))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "معرف التصنيف غير صالح." });

        var existingCategory = await _context.Categories.FirstOrDefaultAsync(c => c.Id == categoryId);
        if (existingCategory == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "التصنيف غير موجود." });

        var linkedProductsCount = await _context.Products.CountAsync(p => p.CategoryId == categoryId && !p.IsDeleted);
        if (linkedProductsCount > 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"لا يمكن حذف هذا التصنيف لوجود ({linkedProductsCount}) أصناف/أجهزة مرتبطة به حالياً. يرجى نقل أو حذف الأصناف التابعة له أولاً."
            });
        }

        return await base.Delete(id);
    }

    [HttpPost("bulk-move")]
    public async Task<IActionResult> BulkMoveProducts([FromBody] CategoryBulkMoveDto dto)
    {
        if (dto == null || dto.FromCategoryId <= 0 || dto.ToCategoryId <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بيانات النقل غير مكتملة." });

        if (dto.FromCategoryId == dto.ToCategoryId)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن النقل لنفس التصنيف الحالي." });

        var fromExists = await _context.Categories.AnyAsync(c => c.Id == dto.FromCategoryId && !c.IsDeleted);
        var toExists = await _context.Categories.AnyAsync(c => c.Id == dto.ToCategoryId && !c.IsDeleted);

        if (!fromExists || !toExists)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أحد التصنيفين غير موجود أو محذوف." });

        var products = await _context.Products.Where(p => p.CategoryId == dto.FromCategoryId && !p.IsDeleted).ToListAsync();
        foreach (var p in products)
        {
            p.CategoryId = dto.ToCategoryId;
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم نقل {products.Count} أصناف بنجاح إلى التصنيف الجديد."
        });
    }
}
