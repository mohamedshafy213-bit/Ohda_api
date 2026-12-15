using ClosedXML.Excel;
using Contracts.DTOs.Compass;
using Contracts.DTOs.ProductItem;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.BaseControllers;
using System.Text.RegularExpressions;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class CompassController : BaseController<Compass, CompassDto, CompassCreateDto, CompassUpdateDto>
{
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly RepositoryContext _context;

    public CompassController(IRepositoryWrapper repositoryWrapper, RepositoryContext context)
    {
        _repositoryWrapper = repositoryWrapper;
        _context = context;
        _repository = repositoryWrapper.Compasses;
    }

    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string? query,
        [FromQuery] int? departmentId,
        [FromQuery] CompassType? type,
        [FromQuery] int? stateId,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate,
        [FromQuery] int? pageNumber = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? source = null)
    {
        var records = await _repositoryWrapper.Compasses.SearchCompassRecordsAsync(
            query, departmentId, type, stateId, startDate, endDate, pageNumber, pageSize, source);

        var users = await _context.Users.AsNoTracking()
            .Select(u => new { u.MilitaryNumber, u.Username, u.PersonName })
            .ToListAsync();
        var usersById = users.Where(u => u.MilitaryNumber > 0 && !string.IsNullOrWhiteSpace(u.PersonName))
            .ToDictionary(u => u.MilitaryNumber, u => (string?)u.PersonName);
        var usersByName = users.Where(u => !string.IsNullOrWhiteSpace(u.Username) && !string.IsNullOrWhiteSpace(u.PersonName))
            .ToDictionary(u => u.Username, u => (string?)u.PersonName, StringComparer.OrdinalIgnoreCase);

        var products = await _context.Products.AsNoTracking()
            .Include(p => p.Category)
            .Where(p => !p.IsDeleted)
            .ToListAsync();
        var productsById = products.ToDictionary(p => p.Id, p => p);
        var productsByName = products
            .GroupBy(p => p.Name.Trim().ToLower())
            .ToDictionary(g => g.Key, g => g.First());

        var dtos = records.Select(c =>
        {
            var rawTrail = c.Type == CompassType.Exit
                ? c.ProductExitRequest?.ApprovalTrail
                : c.ProductEntryRequest?.ApprovalTrail;
            var enrichedTrail = Service_API.Helpers.WorkflowHelper.EnrichApprovalTrailWithPersonNames(rawTrail, usersById, usersByName);

            string? recipientPersonName = c.RecipientName;
            if (!string.IsNullOrWhiteSpace(c.RecipientName) && usersByName.TryGetValue(c.RecipientName, out var matchedPName))
            {
                recipientPersonName = matchedPName;
            }

            Product? matchedProduct = null;
            if (!string.IsNullOrWhiteSpace(c.ProductName) && productsByName.TryGetValue(c.ProductName.Trim().ToLower(), out var prodByName))
            {
                matchedProduct = prodByName;
            }

            return new CompassDto
            {
                Id = c.Id,
                SerialNumber = c.SerialNumber,
                ProductName = c.ProductName,
                ProductId = matchedProduct?.Id,
                CategoryId = matchedProduct?.CategoryId,
                CategoryName = matchedProduct?.Category?.Name,
                RecipientName = c.RecipientName,
                RecipientPersonName = recipientPersonName,
                RecipientUserId = c.Type == CompassType.Exit ? c.ProductExitRequest?.RequestedByUserId : null,
                DelivererPersonName = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.RequestedByUser?.PersonName
                    : c.ProductEntryRequest?.ReceivedByUser?.PersonName,
                DelivererName = c.Type == CompassType.Exit 
                    ? (c.ProductExitRequest?.RequestedByUser?.PersonName ?? c.ProductExitRequest?.RequestedByUser?.Username ?? c.ProductExitRequest?.InsertUserCode)
                    : (c.ProductEntryRequest?.ReceivedByUser?.PersonName ?? c.ProductEntryRequest?.ReceivedByUser?.Username ?? c.ProductEntryRequest?.FromSource),
                DelivererUserId = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.RequestedByUserId
                    : c.ProductEntryRequest?.ReceivedByUserId,
                SupervisorPersonName = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.Supervisor?.PersonName
                    : c.ProductEntryRequest?.Supervisor?.PersonName,
                SupervisorName = c.Type == CompassType.Exit
                    ? (c.ProductExitRequest?.Supervisor?.PersonName ?? c.ProductExitRequest?.Supervisor?.Username)
                    : (c.ProductEntryRequest?.Supervisor?.PersonName ?? c.ProductEntryRequest?.Supervisor?.Username),
                SupervisorId = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.SupervisorId
                    : c.ProductEntryRequest?.SupervisorId,
                ManagerPersonName = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.Manager?.PersonName
                    : c.ProductEntryRequest?.Manager?.PersonName,
                ManagerName = c.Type == CompassType.Exit
                    ? (c.ProductExitRequest?.Manager?.PersonName ?? c.ProductExitRequest?.Manager?.Username)
                    : (c.ProductEntryRequest?.Manager?.PersonName ?? c.ProductEntryRequest?.Manager?.Username),
                ManagerId = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.ManagerId
                    : c.ProductEntryRequest?.ManagerId,
                ApprovalTrail = enrichedTrail,
                RequesterConfirmedDate = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.RequesterConfirmedDate
                    : c.ProductEntryRequest?.RequesterConfirmedDate,
                Purpose = c.Type == CompassType.Exit
                    ? c.ProductExitRequest?.Purpose
                    : (c.ProductEntryRequest?.FromSource != null ? $"توريد من: {c.ProductEntryRequest.FromSource}" : null),
                Place = c.Place,
                ExitDate = c.ExitDate,
                Type = c.Type,
                DepartmentId = c.DepartmentId,
                DepartmentName = c.Department?.Name,
                ProductStateId = c.ProductStateId,
                ProductStateName = c.ProductState?.Name,
                ProductExitRequestId = c.ProductExitRequestId,
                ProductEntryRequestId = c.ProductEntryRequestId,
                DocumentNumber = c.Type == CompassType.Exit
                    ? $"DOC-OUT-{(c.ProductExitRequestId ?? c.Id)}"
                    : (!string.IsNullOrWhiteSpace(c.ProductEntryRequest?.InvoiceNumber) ? c.ProductEntryRequest.InvoiceNumber : $"DOC-IN-{(c.ProductEntryRequestId ?? c.Id)}"),
                OriginalExitDocumentNumber = c.ProductExitRequestId.HasValue
                    ? $"DOC-OUT-{c.ProductExitRequestId.Value}"
                    : (c.Notes != null && c.Notes.Contains("RET-REQ-") ? "DOC-OUT-" + c.Notes.Split("RET-REQ-")[1].Split("]")[0].Split(" ")[0] : null),
                Source = c.Source ?? "Normal",
                CreatedAt = c.InsertDate,
                CreatedBy = c.InsertUserCode,
                Notes = c.Notes
            };
        }).ToList();

        return Ok(new SingleObjectResponseModel<List<CompassDto>>
        {
            IsDone = true,
            ReturnMessage = "Search completed successfully.",
            SingleObject = dtos
        });
    }

    [HttpPost]
    public override async Task<IActionResult> Create([FromBody] CompassCreateDto createDto)
    {
        var initialDto = new CompassInitialEntryCreateDto
        {
            ProductName = createDto.ProductName,
            DepartmentId = createDto.DepartmentId ?? 0,
            SerialNumber = createDto.SerialNumber,
            RecipientName = createDto.RecipientName,
            Notes = createDto.Notes
        };
        return await CreateInitialEntry(initialDto);
    }

    [HttpPost("initial-entry")]
    public async Task<IActionResult> CreateInitialEntry([FromBody] CompassInitialEntryCreateDto createDto)
    {
        if (!await CheckInitialEntryPermissionAsync())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "ليس لديك صلاحية لإدخال عهدة سابقة (Compass.InitialEntry)."
            });
        }

        if (string.IsNullOrWhiteSpace(createDto.ProductName))
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "اسم الجهاز / الصنف مطلوب."
            });
        }

        if (createDto.DepartmentId <= 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "الموقع / الإدارة مطلوبة."
            });
        }

        var dept = await _context.Departments.FirstOrDefaultAsync(d => d.Id == createDto.DepartmentId && !d.IsDeleted);
        if (dept == null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "الموقع / الإدارة المحددة غير موجودة في النظام."
            });
        }

        var userCode = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value 
            ?? User.FindFirst("sub")?.Value 
            ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value 
            ?? "Admin";

        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        bool isSuperAdmin = User.IsInRole("SuperAdmin");
        int branchId = (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            ? _context.CurrentBranchId.Value
            : (int.TryParse(branchClaim, out var bId) && bId > 0 
                ? bId 
                : (isSuperAdmin && createDto.BranchId.HasValue && createDto.BranchId.Value > 0 
                    ? createDto.BranchId.Value 
                    : (dept.BranchId > 0 ? dept.BranchId : 1)));

        // Lookup product if ProductId was provided or by name match for tracking
        Product? linkedProduct = null;
        if (createDto.ProductId.HasValue && createDto.ProductId.Value > 0)
        {
            linkedProduct = await _context.Products
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Id == createDto.ProductId.Value && !p.IsDeleted);
        }
        else if (!string.IsNullOrWhiteSpace(createDto.ProductName))
        {
            linkedProduct = await _context.Products
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Name.Trim().ToLower() == createDto.ProductName.Trim().ToLower() && !p.IsDeleted);
        }

        // If product doesn't exist in catalog yet, auto-create it so all items are 100% tracked in inventory
        if (linkedProduct == null)
        {
            var defaultCat = await _context.Categories.FirstOrDefaultAsync(c => !c.IsDeleted);
            if (defaultCat == null)
            {
                defaultCat = new Category
                {
                    Name = "أجهزة وعُهد عامة",
                    Description = "تصنيف تلقائي لعهد البوصلة",
                    InsertDate = DateTime.UtcNow,
                    InsertUserCode = userCode
                };
                await _context.Categories.AddAsync(defaultCat);
                await _context.SaveChangesAsync();
            }

            string autoSku = $"SKU-{Guid.NewGuid().ToString()[..6].ToUpper()}";
            string autoBarcode = $"BC{DateTime.UtcNow:yyMMddHHmmss}{Random.Shared.Next(10, 99)}";

            linkedProduct = new Product
            {
                Name = createDto.ProductName.Trim(),
                SKU = autoSku,
                Barcode = autoBarcode,
                CategoryId = defaultCat.Id,
                BranchId = branchId,
                UnitPrice = 0,
                PurchasePrice = 0,
                InventoryType = InventoryType.Owned,
                InsertDate = DateTime.UtcNow,
                InsertUserCode = userCode
            };
            await _context.Products.AddAsync(linkedProduct);
            await _context.SaveChangesAsync();

            var inv = new Inventory
            {
                ProductId = linkedProduct.Id,
                BranchId = branchId,
                Quantity = 0,
                MinStock = 5,
                MaxStock = 100,
                InsertDate = DateTime.UtcNow,
                InsertUserCode = userCode
            };
            await _context.Inventories.AddAsync(inv);
            await _context.SaveChangesAsync();
        }

        string finalProductName = linkedProduct.Name;
        string serialNum = string.IsNullOrWhiteSpace(createDto.SerialNumber) 
            ? $"SN-{linkedProduct.SKU}-{DateTime.UtcNow:yyMMddHHmmss}-{Random.Shared.Next(100, 999)}" 
            : createDto.SerialNumber.Trim();

        var compass = new Compass
        {
            ProductName = finalProductName,
            Place = dept.Name,
            DepartmentId = dept.Id,
            SerialNumber = serialNum,
            RecipientName = string.IsNullOrWhiteSpace(createDto.RecipientName) ? dept.Name : createDto.RecipientName.Trim(),
            ExitDate = DateTime.UtcNow,
            Type = CompassType.Exit,
            Source = "InitialEntry",
            Notes = string.IsNullOrWhiteSpace(createDto.Notes) ? "عهدة سابقة مسجلة يدوياً" : createDto.Notes.Trim(),
            BranchId = branchId,
            InsertDate = DateTime.UtcNow,
            InsertUserCode = userCode
        };

        await _context.Compasses.AddAsync(compass);

        // Step: Track physical device in ProductItems under the product (status Exited = custody)
        var existingProductItem = await _context.ProductItems.IgnoreQueryFilters()
            .FirstOrDefaultAsync(pi => pi.SerialNumber == serialNum && pi.BranchId == branchId && !pi.IsDeleted);

        if (existingProductItem == null)
        {
            var newProductItem = new ProductItem
            {
                ProductId = linkedProduct.Id,
                BranchId = branchId,
                SerialNumber = serialNum,
                QRCode = serialNum,
                Status = ProductItemStatus.Exited,
                RecipientName = compass.RecipientName,
                Place = dept.Name,
                ExitDate = compass.ExitDate,
                Notes = compass.Notes,
                InsertDate = DateTime.UtcNow,
                InsertUserCode = userCode
            };
            await _context.ProductItems.AddAsync(newProductItem);
        }
        else
        {
            existingProductItem.ProductId = linkedProduct.Id;
            existingProductItem.Status = ProductItemStatus.Exited;
            existingProductItem.RecipientName = compass.RecipientName;
            existingProductItem.Place = dept.Name;
            existingProductItem.ExitDate = compass.ExitDate;
            existingProductItem.Notes = compass.Notes;
            existingProductItem.LastUpdate = DateTime.UtcNow;
            existingProductItem.UpdateUserCode = userCode;
        }

        await _context.SaveChangesAsync();

        _repositoryWrapper.Products.InvalidateCache();
        _repositoryWrapper.Inventories.InvalidateCache();
        _repositoryWrapper.ProductItems.InvalidateCache();
        _repositoryWrapper.Compasses.InvalidateCache();

        var resultDto = new CompassDto
        {
            Id = compass.Id,
            ProductName = compass.ProductName,
            ProductId = linkedProduct?.Id,
            CategoryId = linkedProduct?.CategoryId,
            CategoryName = linkedProduct?.Category?.Name,
            Place = compass.Place,
            DepartmentId = compass.DepartmentId,
            DepartmentName = dept.Name,
            SerialNumber = compass.SerialNumber,
            RecipientName = compass.RecipientName,
            ExitDate = compass.ExitDate,
            Type = compass.Type,
            Source = compass.Source,
            CreatedAt = compass.InsertDate,
            CreatedBy = compass.InsertUserCode,
            Notes = compass.Notes
        };

        return Ok(new SingleObjectResponseModel<CompassDto>
        {
            IsDone = true,
            ReturnMessage = "تم تسجيل العهدة السابقة في البوصلة وتتبعها في المخزون بنجاح.",
            SingleObject = resultDto
        });
    }

    [HttpPut("{id}")]
    public override async Task<IActionResult> Update([FromRoute] string id, [FromBody] CompassUpdateDto updateDto)
    {
        if (int.TryParse(id, out var intId))
        {
            var initialUpdateDto = new CompassInitialEntryUpdateDto
            {
                ProductName = updateDto.ProductName,
                DepartmentId = updateDto.DepartmentId ?? 0,
                SerialNumber = updateDto.SerialNumber,
                RecipientName = updateDto.RecipientName,
                Notes = updateDto.Notes
            };
            return await UpdateInitialEntry(intId, initialUpdateDto);
        }
        return BadRequest("معرف السجل غير صحيح.");
    }

    [HttpPut("initial-entry/{id:int}")]
    public async Task<IActionResult> UpdateInitialEntry([FromRoute] int id, [FromBody] CompassInitialEntryUpdateDto updateDto)
    {
        if (!await CheckInitialEntryPermissionAsync())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "ليس لديك صلاحية لتعديل سجلات العهدة السابقة (Compass.InitialEntry)."
            });
        }

        var compass = await _context.Compasses
            .Include(c => c.Department)
            .FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted);

        if (compass == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "السجل غير موجود."
            });
        }

        if (compass.Source != "InitialEntry" || compass.ProductExitRequestId != null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن تعديل هذا السجل لأنه ناتج عن دورة صرف مخزني نظامية وليس عهدة سابقة."
            });
        }

        if (string.IsNullOrWhiteSpace(updateDto.ProductName))
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "اسم الجهاز / الصنف مطلوب."
            });
        }

        if (updateDto.DepartmentId <= 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "الموقع / الإدارة مطلوبة."
            });
        }

        var dept = await _context.Departments.FirstOrDefaultAsync(d => d.Id == updateDto.DepartmentId && !d.IsDeleted);
        if (dept == null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "الموقع / الإدارة المحددة غير موجودة في النظام."
            });
        }

        var userCode = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value 
            ?? User.FindFirst("sub")?.Value 
            ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value 
            ?? "Admin";

        // Lookup product if updated
        Product? linkedProduct = null;
        if (updateDto.ProductId.HasValue && updateDto.ProductId.Value > 0)
        {
            linkedProduct = await _context.Products
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Id == updateDto.ProductId.Value && !p.IsDeleted);
        }
        else if (!string.IsNullOrWhiteSpace(updateDto.ProductName))
        {
            linkedProduct = await _context.Products
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Name.Trim().ToLower() == updateDto.ProductName.Trim().ToLower() && !p.IsDeleted);
        }

        string oldSerial = compass.SerialNumber;
        string newSerial = !string.IsNullOrWhiteSpace(updateDto.SerialNumber) ? updateDto.SerialNumber.Trim() : oldSerial;

        compass.ProductName = linkedProduct != null ? linkedProduct.Name : updateDto.ProductName.Trim();
        compass.DepartmentId = dept.Id;
        compass.Place = dept.Name;
        compass.SerialNumber = newSerial;
        if (!string.IsNullOrWhiteSpace(updateDto.RecipientName))
        {
            compass.RecipientName = updateDto.RecipientName.Trim();
        }
        if (updateDto.Notes != null)
        {
            compass.Notes = updateDto.Notes.Trim();
        }
        compass.UpdateUserCode = userCode;
        compass.LastUpdate = DateTime.UtcNow;

        // Update tracked ProductItem if exists
        var existingItem = await _context.ProductItems.IgnoreQueryFilters()
            .FirstOrDefaultAsync(pi => (pi.SerialNumber == oldSerial || pi.SerialNumber == newSerial) && pi.BranchId == compass.BranchId && !pi.IsDeleted);

        if (existingItem != null)
        {
            if (linkedProduct != null) existingItem.ProductId = linkedProduct.Id;
            existingItem.SerialNumber = newSerial;
            existingItem.QRCode = newSerial;
            existingItem.Place = dept.Name;
            existingItem.RecipientName = compass.RecipientName;
            existingItem.Notes = compass.Notes;
            existingItem.LastUpdate = DateTime.UtcNow;
            existingItem.UpdateUserCode = userCode;
        }
        else if (linkedProduct != null)
        {
            var newProductItem = new ProductItem
            {
                ProductId = linkedProduct.Id,
                BranchId = compass.BranchId,
                SerialNumber = newSerial,
                QRCode = newSerial,
                Status = ProductItemStatus.Exited,
                RecipientName = compass.RecipientName,
                Place = dept.Name,
                ExitDate = compass.ExitDate,
                Notes = compass.Notes,
                InsertDate = DateTime.UtcNow,
                InsertUserCode = userCode
            };
            await _context.ProductItems.AddAsync(newProductItem);
        }

        await _context.SaveChangesAsync();

        var resultDto = new CompassDto
        {
            Id = compass.Id,
            ProductName = compass.ProductName,
            ProductId = linkedProduct?.Id,
            CategoryId = linkedProduct?.CategoryId,
            CategoryName = linkedProduct?.Category?.Name,
            Place = compass.Place,
            DepartmentId = compass.DepartmentId,
            DepartmentName = dept.Name,
            SerialNumber = compass.SerialNumber,
            RecipientName = compass.RecipientName,
            ExitDate = compass.ExitDate,
            Type = compass.Type,
            Source = compass.Source,
            CreatedAt = compass.InsertDate,
            CreatedBy = compass.InsertUserCode,
            Notes = compass.Notes
        };

        return Ok(new SingleObjectResponseModel<CompassDto>
        {
            IsDone = true,
            ReturnMessage = "تم تحديث بيانات العهدة السابقة بنجاح.",
            SingleObject = resultDto
        });
    }

    [HttpDelete("{id}")]
    public override async Task<IActionResult> Delete([FromRoute] string id)
    {
        if (int.TryParse(id, out var intId))
        {
            return await DeleteInitialEntry(intId);
        }
        return BadRequest("معرف السجل غير صحيح.");
    }

    [HttpDelete("initial-entry/{id:int}")]
    public async Task<IActionResult> DeleteInitialEntry([FromRoute] int id)
    {
        if (!await CheckDeletePermissionAsync())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "ليس لديك صلاحية لحذف سجلات العهدة من البوصلة (Compass.Delete)."
            });
        }

        var compass = await _context.Compasses.FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted);
        if (compass == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "السجل غير موجود."
            });
        }

        if (compass.Source != "InitialEntry" || compass.ProductExitRequestId != null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن حذف هذا السجل لأنه ناتج عن دورة صرف مخزني نظامية."
            });
        }

        var userCode = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value 
            ?? User.FindFirst("sub")?.Value 
            ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value 
            ?? "Admin";

        compass.IsDeleted = true;
        compass.DeleteDate = DateTime.UtcNow;
        compass.DeleteUserCode = userCode;

        // Clean up corresponding ProductItem if tracked from initial entry
        var associatedItem = await _context.ProductItems.IgnoreQueryFilters()
            .FirstOrDefaultAsync(pi => pi.SerialNumber == compass.SerialNumber && pi.BranchId == compass.BranchId && !pi.IsDeleted && pi.ProductExitRequestId == null);
        if (associatedItem != null)
        {
            associatedItem.IsDeleted = true;
            associatedItem.DeleteDate = DateTime.UtcNow;
            associatedItem.DeleteUserCode = userCode;
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<bool>
        {
            IsDone = true,
            ReturnMessage = "تم حذف سجل العهدة السابقة بنجاح.",
            SingleObject = true
        });
    }

    private async Task<bool> CheckInitialEntryPermissionAsync()
    {
        var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier) 
            ?? User.FindFirst("sub") 
            ?? User.FindFirst("id") 
            ?? User.FindFirst("nameid");

        if (claim == null || !long.TryParse(claim.Value, out var userId))
            return false;

        var user = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.MilitaryNumber == userId && !u.IsDeleted);
        if (user == null)
            return false;

        // Strictly check explicit permission for /compass/initial-entry (no role bypass so removing authority takes effect immediately)
        var targetPages = await _context.Pages.IgnoreQueryFilters()
            .Where(p => !p.IsDeleted && (p.Path == "/compass/initial-entry" || p.Path == "Compass.InitialEntry" || p.Path == "/ohda/compass/initial-entry"))
            .Select(p => p.Id)
            .ToListAsync();

        if (targetPages.Any())
        {
            var userPerm = await _context.UserPagePermissions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(up => up.UserId == userId && targetPages.Contains(up.PageId));

            if (userPerm != null)
            {
                return !userPerm.IsDeleted;
            }

            if (user.UserGroupId.HasValue)
            {
                var groupPerm = await _context.GroupPagePermissions.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(gp => gp.UserGroupId == user.UserGroupId.Value && targetPages.Contains(gp.PageId) && !gp.IsDeleted);
                if (groupPerm != null)
                    return true;
            }
        }

        return false;
    }

    private async Task<bool> CheckDeletePermissionAsync()
    {
        var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier) 
            ?? User.FindFirst("sub") 
            ?? User.FindFirst("id") 
            ?? User.FindFirst("nameid");

        if (claim == null || !long.TryParse(claim.Value, out var userId))
            return false;

        var user = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.MilitaryNumber == userId && !u.IsDeleted);
        if (user == null)
            return false;

        // Check if user has /compass/delete or /compass/initial-entry permission (no role bypass)
        var targetPages = await _context.Pages.IgnoreQueryFilters()
            .Where(p => !p.IsDeleted && (p.Path == "/compass/delete" || p.Path == "/compass/initial-entry" || p.Path == "Compass.Delete" || p.Path == "Compass.InitialEntry" || p.Path == "/ohda/compass/delete" || p.Path == "/ohda/compass/initial-entry"))
            .Select(p => p.Id)
            .ToListAsync();

        if (targetPages.Any())
        {
            var userPerm = await _context.UserPagePermissions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(up => up.UserId == userId && targetPages.Contains(up.PageId));

            if (userPerm != null)
            {
                return !userPerm.IsDeleted;
            }

            if (user.UserGroupId.HasValue)
            {
                var groupPerm = await _context.GroupPagePermissions.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(gp => gp.UserGroupId == user.UserGroupId.Value && targetPages.Contains(gp.PageId) && !gp.IsDeleted);
                if (groupPerm != null)
                    return true;
            }
        }

        return false;
    }

    [HttpGet("export")]
    public async Task<IActionResult> ExportToExcel(
        [FromQuery] string? query,
        [FromQuery] int? departmentId,
        [FromQuery] CompassType? type,
        [FromQuery] int? stateId,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate)
    {
        var records = await _repositoryWrapper.Compasses.SearchCompassRecordsAsync(
            query, departmentId, type, stateId, startDate, endDate, 1, 5000);

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("بوصلة العهد والأجهزة");
        worksheet.RightToLeft = true;

        // Headers
        worksheet.Cell(1, 1).Value = "رقم المستند";
        worksheet.Cell(1, 2).Value = "الرقم التسلسلي (S/N)";
        worksheet.Cell(1, 3).Value = "اسم الصنف / الجهاز";
        worksheet.Cell(1, 4).Value = "نوع الحركة";
        worksheet.Cell(1, 5).Value = "المستلم";
        worksheet.Cell(1, 6).Value = "المسلم / مقدم الطلب";
        worksheet.Cell(1, 7).Value = "الجهة / مكان الصرف";
        worksheet.Cell(1, 8).Value = "القسم";
        worksheet.Cell(1, 9).Value = "الحالة الفنية";
        worksheet.Cell(1, 10).Value = "التاريخ والوقت";
        worksheet.Cell(1, 11).Value = "المعتمد الأول (المشرف)";
        worksheet.Cell(1, 12).Value = "المعتمد الثاني (المدير)";
        worksheet.Cell(1, 13).Value = "مستند الصرف الأصلي المرتبط";
        worksheet.Cell(1, 14).Value = "الملاحظات والبيان";

        var headerRow = worksheet.Row(1);
        headerRow.Style.Font.Bold = true;
        headerRow.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B");
        headerRow.Style.Font.SetFontColor(XLColor.White);
        headerRow.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        int rowIdx = 2;
        foreach (var c in records)
        {
            string docNum = c.Type == CompassType.Exit
                ? $"DOC-OUT-{(c.ProductExitRequestId ?? c.Id)}"
                : (!string.IsNullOrWhiteSpace(c.ProductEntryRequest?.InvoiceNumber) ? c.ProductEntryRequest.InvoiceNumber : $"DOC-IN-{(c.ProductEntryRequestId ?? c.Id)}");

            string origDocNum = c.ProductExitRequestId.HasValue
                ? $"DOC-OUT-{c.ProductExitRequestId.Value}"
                : (c.Notes != null && c.Notes.Contains("RET-REQ-") ? "DOC-OUT-" + c.Notes.Split("RET-REQ-")[1].Split("]")[0].Split(" ")[0] : "-");

            string deliverer = c.Type == CompassType.Exit 
                ? (c.ProductExitRequest?.RequestedByUser?.PersonName ?? c.ProductExitRequest?.RequestedByUser?.Username ?? c.ProductExitRequest?.InsertUserCode ?? "-")
                : (c.ProductEntryRequest?.ReceivedByUser?.PersonName ?? c.ProductEntryRequest?.ReceivedByUser?.Username ?? c.ProductEntryRequest?.FromSource ?? "-");

            string supervisor = c.Type == CompassType.Exit
                ? (c.ProductExitRequest?.Supervisor?.PersonName ?? c.ProductExitRequest?.Supervisor?.Username ?? "-")
                : (c.ProductEntryRequest?.Supervisor?.PersonName ?? c.ProductEntryRequest?.Supervisor?.Username ?? "-");

            string manager = c.Type == CompassType.Exit
                ? (c.ProductExitRequest?.Manager?.PersonName ?? c.ProductExitRequest?.Manager?.Username ?? "-")
                : (c.ProductEntryRequest?.Manager?.PersonName ?? c.ProductEntryRequest?.Manager?.Username ?? "-");

            worksheet.Cell(rowIdx, 1).Value = docNum;
            worksheet.Cell(rowIdx, 2).Value = c.SerialNumber;
            worksheet.Cell(rowIdx, 3).Value = c.ProductName;
            worksheet.Cell(rowIdx, 4).Value = c.Type == CompassType.Entry ? "دخول" : "خروج";
            worksheet.Cell(rowIdx, 5).Value = c.RecipientName;
            worksheet.Cell(rowIdx, 6).Value = deliverer;
            worksheet.Cell(rowIdx, 7).Value = c.Place;
            worksheet.Cell(rowIdx, 8).Value = c.Department?.Name ?? "-";
            worksheet.Cell(rowIdx, 9).Value = c.ProductState?.Name ?? "-";
            worksheet.Cell(rowIdx, 10).Value = c.ExitDate.ToString("yyyy-MM-dd HH:mm");
            worksheet.Cell(rowIdx, 11).Value = supervisor;
            worksheet.Cell(rowIdx, 12).Value = manager;
            worksheet.Cell(rowIdx, 13).Value = origDocNum;
            worksheet.Cell(rowIdx, 14).Value = c.Notes ?? "-";

            if (rowIdx % 2 == 1)
            {
                worksheet.Row(rowIdx).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
            }

            rowIdx++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();

        string filename = $"Ohda_Compass_Export_{DateTime.UtcNow:yyyyMMdd_HHmmss}.xlsx";
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", filename);
    }

    [HttpGet("template")]
    [AllowAnonymous]
    public async Task<IActionResult> DownloadTemplate()
    {
        using var workbook = new XLWorkbook();

        var categories = await _context.Categories.IgnoreQueryFilters().AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Id).ToListAsync();
        var departments = await _context.Departments.IgnoreQueryFilters().AsNoTracking().Where(d => !d.IsDeleted).OrderBy(d => d.Id).ToListAsync();
        var states = await _context.ProductStates.IgnoreQueryFilters().AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Id).ToListAsync();
        var branches = await _context.Branches.AsNoTracking().Where(b => !b.IsDeleted).OrderBy(b => b.Id).ToListAsync();

        string sampleCat = categories.FirstOrDefault()?.Id.ToString() ?? "1";
        string sampleDept = departments.FirstOrDefault()?.Name ?? "مكتب النظم والمعلومات";
        string sampleState = states.FirstOrDefault()?.Id.ToString() ?? "1";

        // 1. Main Data Entry Sheet (Simplified & Direct)
        var dataSheet = workbook.Worksheets.Add("بيانات البوصلة - Compass Data");
        dataSheet.RightToLeft = true;

        dataSheet.Cell(1, 1).Value = "اسم الصنف / الجهاز (Product Name) *";
        dataSheet.Cell(1, 2).Value = "الرقم التسلسلي (Serial Number) *";
        dataSheet.Cell(1, 3).Value = "التصنيف (رقم أو اسم) / Category";
        dataSheet.Cell(1, 4).Value = "المستلم / حامل العهدة (Recipient Name)";
        dataSheet.Cell(1, 5).Value = "القسم / مكان التواجد (رقم أو اسم) / Dept";
        dataSheet.Cell(1, 6).Value = "الحالة الفنية (رقم أو اسم) / State";
        dataSheet.Cell(1, 7).Value = "نوع الحركة (1=مخزن / 2=عهدة منصرفة)";
        dataSheet.Cell(1, 8).Value = "التاريخ (YYYY-MM-DD)";
        dataSheet.Cell(1, 9).Value = "ملاحظات / مواصفات (Notes)";

        var headerRow = dataSheet.Row(1);
        headerRow.Style.Font.Bold = true;
        headerRow.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B");
        headerRow.Style.Font.SetFontColor(XLColor.White);
        headerRow.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        headerRow.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        headerRow.Height = 30;

        // Sample guide rows
        dataSheet.Cell(2, 1).Value = "طابعة HP LaserJet 2015";
        dataSheet.Cell(2, 2).Value = "CNB1234567";
        dataSheet.Cell(2, 3).Value = sampleCat;
        dataSheet.Cell(2, 4).Value = "ملازم أول / أحمد علي";
        dataSheet.Cell(2, 5).Value = sampleDept;
        dataSheet.Cell(2, 6).Value = sampleState;
        dataSheet.Cell(2, 7).Value = 2;
        dataSheet.Cell(2, 8).Value = DateTime.UtcNow.ToString("yyyy-MM-dd");
        dataSheet.Cell(2, 9).Value = "عهدة تشغيلية للمكتب";

        dataSheet.Cell(3, 1).Value = "Switch 3Com 4200 24-Port";
        dataSheet.Cell(3, 2).Value = "SW-3COM-98765";
        dataSheet.Cell(3, 3).Value = sampleCat;
        dataSheet.Cell(3, 4).Value = "أمين المخزن";
        dataSheet.Cell(3, 5).Value = "المخزن الرئيسي";
        dataSheet.Cell(3, 6).Value = sampleState;
        dataSheet.Cell(3, 7).Value = 1;
        dataSheet.Cell(3, 8).Value = DateTime.UtcNow.ToString("yyyy-MM-dd");
        dataSheet.Cell(3, 9).Value = "رصيد وارد للمستودع";

        var sampleRange = dataSheet.Range(2, 1, 3, 9);
        sampleRange.Style.Fill.BackgroundColor = XLColor.FromArgb(245, 247, 250);
        sampleRange.Style.Font.SetFontColor(XLColor.FromArgb(70, 80, 95));

        dataSheet.SheetView.FreezeRows(1);
        dataSheet.Columns().AdjustToContents(18.0, 45.0);

        // 2. Categories Lookup Sheet
        var catSheet = workbook.Worksheets.Add("أرقام التصنيفات (Categories)");
        catSheet.RightToLeft = true;
        catSheet.Cell(1, 1).Value = "رقم التصنيف (Category ID)";
        catSheet.Cell(1, 2).Value = "اسم التصنيف (Category Name)";
        catSheet.Cell(1, 3).Value = "الوصف (Description)";
        StyleLookupHeader(catSheet.Row(1), "#2563EB");
        int cIdx = 2;
        foreach (var c in categories)
        {
            catSheet.Cell(cIdx, 1).Value = c.Id;
            catSheet.Cell(cIdx, 2).Value = c.Name;
            catSheet.Cell(cIdx, 3).Value = c.Description ?? "-";
            cIdx++;
        }
        catSheet.Columns().AdjustToContents(18.0, 45.0);

        // 3. Departments Lookup Sheet
        var deptSheet = workbook.Worksheets.Add("دليل الأقسام (Departments)");
        deptSheet.RightToLeft = true;
        deptSheet.Cell(1, 1).Value = "رقم القسم (Department ID)";
        deptSheet.Cell(1, 2).Value = "اسم القسم (Department Name)";
        StyleLookupHeader(deptSheet.Row(1), "#D97706");
        int dIdx = 2;
        foreach (var d in departments)
        {
            deptSheet.Cell(dIdx, 1).Value = d.Id;
            deptSheet.Cell(dIdx, 2).Value = d.Name;
            dIdx++;
        }
        deptSheet.Columns().AdjustToContents(18.0, 45.0);

        // 4. Product States Lookup Sheet
        var stateSheet = workbook.Worksheets.Add("دليل الحالات (States)");
        stateSheet.RightToLeft = true;
        stateSheet.Cell(1, 1).Value = "رقم الحالة (State ID)";
        stateSheet.Cell(1, 2).Value = "اسم الحالة (State Name)";
        stateSheet.Cell(1, 3).Value = "الكود (Code)";
        StyleLookupHeader(stateSheet.Row(1), "#4F46E5");
        int sIdx = 2;
        foreach (var s in states)
        {
            stateSheet.Cell(sIdx, 1).Value = s.Id;
            stateSheet.Cell(sIdx, 2).Value = s.Name;
            stateSheet.Cell(sIdx, 3).Value = s.Code ?? "-";
            sIdx++;
        }
        stateSheet.Columns().AdjustToContents(18.0, 45.0);

        // 5. Branches Lookup Sheet
        var branchSheet = workbook.Worksheets.Add("دليل الفروع (Branches)");
        branchSheet.RightToLeft = true;
        branchSheet.Cell(1, 1).Value = "رقم الفرع (Branch ID)";
        branchSheet.Cell(1, 2).Value = "كود الفرع (Code)";
        branchSheet.Cell(1, 3).Value = "اسم الفرع (Branch Name)";
        StyleLookupHeader(branchSheet.Row(1), "#047857");
        int bIdx = 2;
        foreach (var b in branches)
        {
            branchSheet.Cell(bIdx, 1).Value = b.Id;
            branchSheet.Cell(bIdx, 2).Value = b.Code;
            branchSheet.Cell(bIdx, 3).Value = b.Name;
            bIdx++;
        }
        branchSheet.Columns().AdjustToContents(18.0, 45.0);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();

        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Compass_Master_Template.xlsx");
    }

    private static void StyleLookupHeader(IXLRow row, string hexColor)
    {
        row.Style.Font.Bold = true;
        row.Style.Fill.BackgroundColor = XLColor.FromHtml(hexColor);
        row.Style.Font.SetFontColor(XLColor.White);
        row.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    private static string GetCellString(IXLCell cell)
    {
        if (cell == null || cell.IsEmpty()) return string.Empty;
        try
        {
            return cell.Value.ToString()?.Trim() ?? string.Empty;
        }
        catch
        {
            return cell.GetFormattedString()?.Trim() ?? string.Empty;
        }
    }

    private static DateTime ParseUtcDate(IXLCell cell, DateTime fallback)
    {
        if (cell == null || cell.IsEmpty()) return fallback;
        try
        {
            if (cell.DataType == XLDataType.DateTime)
            {
                var dt = cell.GetDateTime();
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            }
        }
        catch { }

        string str = GetCellString(cell);
        if (DateTime.TryParse(str, out var parsed))
        {
            return DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        }
        return fallback;
    }

    [HttpPost("import")]
    [Authorize]
    public async Task<IActionResult> ImportCompassExcel(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "الرجاء اختيار ملف إكسيل صالح للرفع."
            });
        }

        try
        {
            using var stream = file.OpenReadStream();
            using var workbook = new XLWorkbook(stream);
            var worksheet = workbook.Worksheet(1);
            var rows = worksheet.RowsUsed().ToList();

            if (rows.Count <= 1)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "ملف الإكسيل فارغ أو لا يحتوي على صفوف بيانات صالحة."
                });
            }

            // Detect header row dynamically
            int headerRowIndex = 0;
            for (int r = 0; r < Math.Min(5, rows.Count); r++)
            {
                var text = string.Join(" ", rows[r].CellsUsed().Select(c => GetCellString(c).ToLower()));
                if (text.Contains("صنف") || text.Contains("جهاز") || text.Contains("product") || text.Contains("serial") || text.Contains("تسلسلي"))
                {
                    headerRowIndex = r;
                    break;
                }
            }

            var headerRow = rows[headerRowIndex];
            int totalCols = headerRow.LastCellUsed()?.Address.ColumnNumber ?? 9;

            int branchCol = 0, catCol = 0, productCol = 0, serialCol = 0;
            int stateCol = 0, recipientCol = 0, placeCol = 0, dateCol = 0, typeCol = 0, notesCol = 0;

            for (int c = 1; c <= totalCols; c++)
            {
                string h = GetCellString(headerRow.Cell(c)).ToLower();
                if (h.Contains("فرع") || h.Contains("branch")) branchCol = c;
                else if (h.Contains("تصنيف") || h.Contains("category") || h.Contains("فئة")) catCol = c;
                else if (h.Contains("اسم الصنف") || h.Contains("الجهاز") || h.Contains("product")) productCol = c;
                else if (h.Contains("تسلسلي") || h.Contains("مسلسل") || h.Contains("سيريال") || h.Contains("serial")) serialCol = c;
                else if (h.Contains("حالة") || h.Contains("state")) stateCol = c;
                else if (h.Contains("مستلم") || h.Contains("حامل") || h.Contains("recipient")) recipientCol = c;
                else if (h.Contains("قسم") || h.Contains("تواجد") || h.Contains("مكان") || h.Contains("place") || h.Contains("dept")) placeCol = c;
                else if (h.Contains("تاريخ") || h.Contains("date")) dateCol = c;
                else if (h.Contains("نوع") || h.Contains("حركة") || h.Contains("type")) typeCol = c;
                else if (h.Contains("ملاحظات") || h.Contains("مواصفات") || h.Contains("notes")) notesCol = c;
            }

            // Fallback positional mapping if headers weren't matched
            if (productCol == 0 && serialCol == 0)
            {
                if (totalCols >= 10)
                {
                    branchCol = 1; catCol = 2; productCol = 3; serialCol = 4; stateCol = 5;
                    recipientCol = 6; placeCol = 7; dateCol = 8; typeCol = 9; notesCol = 10;
                }
                else if (totalCols >= 7)
                {
                    productCol = 1; serialCol = 2; catCol = 3; recipientCol = 4; placeCol = 5;
                    stateCol = 6; typeCol = 7; dateCol = 8; notesCol = 9;
                }
                else
                {
                    serialCol = 1; productCol = 2; recipientCol = 3; placeCol = 4; dateCol = 5; notesCol = 6;
                }
            }

            var allBranches = await _context.Branches.AsNoTracking().Where(b => !b.IsDeleted).ToListAsync();
            var allCategories = await _context.Categories.IgnoreQueryFilters().AsNoTracking().Where(c => !c.IsDeleted).ToListAsync();
            var allDepartments = await _context.Departments.IgnoreQueryFilters().AsNoTracking().Where(d => !d.IsDeleted).ToListAsync();
            var allStates = await _context.ProductStates.IgnoreQueryFilters().AsNoTracking().Where(s => !s.IsDeleted).ToListAsync();

            var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
            int defaultBranchId = (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
                ? _context.CurrentBranchId.Value
                : (int.TryParse(branchClaim, out var claimBId) && claimBId > 0 ? claimBId : (allBranches.FirstOrDefault()?.Id ?? 1));
            int defaultCategoryId = allCategories.FirstOrDefault()?.Id ?? 0;
            int defaultStateId = allStates.FirstOrDefault()?.Id ?? 1;

            var currentUsername = User.Identity?.Name ?? "CompassImporter";
            var userEntity = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username == currentUsername || u.MilitaryNumber.ToString() == currentUsername);
            var userCode = userEntity?.PersonName ?? currentUsername;

            int createdProductsCount = 0;
            int createdProductItemsCount = 0;
            int updatedProductItemsCount = 0;
            int createdInventoriesCount = 0;
            int importedCompassCount = 0;

            var dataRows = rows.Skip(headerRowIndex + 1);

            foreach (var row in dataRows)
            {
                int branchId = defaultBranchId;
                if (branchCol > 0)
                {
                    string branchVal = GetCellString(row.Cell(branchCol));
                    if (int.TryParse(branchVal, out int bId) && allBranches.Any(b => b.Id == bId))
                    {
                        branchId = bId;
                    }
                    else if (!string.IsNullOrWhiteSpace(branchVal))
                    {
                        var foundBranch = allBranches.FirstOrDefault(b => b.Code.Equals(branchVal, StringComparison.OrdinalIgnoreCase) || b.Name.Equals(branchVal, StringComparison.OrdinalIgnoreCase));
                        if (foundBranch != null) branchId = foundBranch.Id;
                    }
                }

                string productName = productCol > 0 ? GetCellString(row.Cell(productCol)) : string.Empty;
                string serialNumber = serialCol > 0 ? GetCellString(row.Cell(serialCol)) : string.Empty;

                if (string.IsNullOrWhiteSpace(productName) && string.IsNullOrWhiteSpace(serialNumber))
                {
                    continue;
                }

                // Resolve Category by ID or Name
                int categoryId = defaultCategoryId;
                if (catCol > 0)
                {
                    string catVal = GetCellString(row.Cell(catCol));
                    if (int.TryParse(catVal, out int cId) && allCategories.Any(c => c.Id == cId))
                    {
                        categoryId = cId;
                    }
                    else if (!string.IsNullOrWhiteSpace(catVal))
                    {
                        var foundCat = allCategories.FirstOrDefault(c => c.Name.Trim().Equals(catVal, StringComparison.OrdinalIgnoreCase));
                        if (foundCat != null)
                        {
                            categoryId = foundCat.Id;
                        }
                        else
                        {
                            var newCat = new Category { Name = catVal, BranchId = branchId, InsertDate = DateTime.UtcNow, InsertUserCode = userCode };
                            _context.Categories.Add(newCat);
                            await _context.SaveChangesAsync();
                            allCategories.Add(newCat);
                            categoryId = newCat.Id;
                        }
                    }
                }

                // Resolve State by ID or Name
                int stateId = defaultStateId;
                if (stateCol > 0)
                {
                    string stateVal = GetCellString(row.Cell(stateCol));
                    if (int.TryParse(stateVal, out int sId) && allStates.Any(s => s.Id == sId))
                    {
                        stateId = sId;
                    }
                    else if (!string.IsNullOrWhiteSpace(stateVal))
                    {
                        var foundState = allStates.FirstOrDefault(s => s.Name.Contains(stateVal, StringComparison.OrdinalIgnoreCase));
                        if (foundState != null) stateId = foundState.Id;
                    }
                }

                string recipientName = recipientCol > 0 ? GetCellString(row.Cell(recipientCol)) : string.Empty;
                string place = placeCol > 0 ? GetCellString(row.Cell(placeCol)) : string.Empty;
                DateTime exitDate = dateCol > 0 ? ParseUtcDate(row.Cell(dateCol), DateTime.UtcNow) : DateTime.UtcNow;

                CompassType type = CompassType.Exit;
                if (typeCol > 0)
                {
                    string typeVal = GetCellString(row.Cell(typeCol));
                    if (typeVal == "1" || typeVal.Contains("دخول") || typeVal.Equals("Entry", StringComparison.OrdinalIgnoreCase) || typeVal.Contains("مخزن"))
                    {
                        type = CompassType.Entry;
                    }
                }

                string notes = notesCol > 0 ? GetCellString(row.Cell(notesCol)) : string.Empty;

                if (string.IsNullOrWhiteSpace(productName))
                {
                    productName = "صنف (" + serialNumber + ")";
                }

                if (string.IsNullOrWhiteSpace(serialNumber))
                {
                    serialNumber = $"SN-{Guid.NewGuid().ToString().Substring(0, 8).ToUpper()}";
                }

                // Resolve Department by ID or Name
                int? departmentId = null;
                if (!string.IsNullOrWhiteSpace(place))
                {
                    if (int.TryParse(place, out int dId))
                    {
                        var foundById = allDepartments.FirstOrDefault(d => d.Id == dId);
                        if (foundById != null)
                        {
                            departmentId = foundById.Id;
                            place = foundById.Name;
                        }
                    }
                    else
                    {
                        var foundDept = allDepartments.FirstOrDefault(d => d.Name.Equals(place, StringComparison.OrdinalIgnoreCase) || place.Contains(d.Name));
                        if (foundDept != null)
                        {
                            departmentId = foundDept.Id;
                        }
                    }
                }

                // Step 1: Ensure Category exists
                if (categoryId == 0 || !allCategories.Any(c => c.Id == categoryId))
                {
                    var firstCat = allCategories.FirstOrDefault();
                    if (firstCat == null)
                    {
                        firstCat = new Category { Name = "أجهزة ومعدات عامة", BranchId = branchId, InsertDate = DateTime.UtcNow, InsertUserCode = userCode };
                        _context.Categories.Add(firstCat);
                        await _context.SaveChangesAsync();
                        allCategories.Add(firstCat);
                    }
                    categoryId = firstCat.Id;
                }

                // Step 2: Auto-Create Product in Products Table if not existing
                var existingProduct = await _context.Products.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(p => p.Name.ToLower() == productName.ToLower() && p.BranchId == branchId && !p.IsDeleted);

                int productId;
                if (existingProduct == null)
                {
                    var newProduct = new Product
                    {
                        Name = productName,
                        CategoryId = categoryId,
                        BranchId = branchId,
                        SKU = $"PRD-{DateTime.UtcNow.Ticks.ToString().Substring(11)}-{Guid.NewGuid().ToString().Substring(0, 4).ToUpper()}",
                        Barcode = $"BAR-{DateTime.UtcNow.Ticks.ToString().Substring(11)}",
                        InventoryType = InventoryType.Purchased,
                        UnitPrice = 0,
                        PurchasePrice = 0,
                        AssetValue = 0,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    _context.Products.Add(newProduct);
                    await _context.SaveChangesAsync();
                    createdProductsCount++;
                    productId = newProduct.Id;
                }
                else
                {
                    productId = existingProduct.Id;
                }

                // Step 3: Ensure Inventory record exists in Inventories Table
                var existingInventory = await _context.Inventories.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(i => i.ProductId == productId && i.BranchId == branchId && !i.IsDeleted);

                if (existingInventory == null)
                {
                    existingInventory = new Inventory
                    {
                        ProductId = productId,
                        BranchId = branchId,
                        Quantity = (type == CompassType.Entry ? 1 : 0),
                        MinStock = 1,
                        MaxStock = 100,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    _context.Inventories.Add(existingInventory);
                    await _context.SaveChangesAsync();
                    createdInventoriesCount++;
                }
                else if (type == CompassType.Entry)
                {
                    existingInventory.Quantity += 1;
                    existingInventory.LastUpdate = DateTime.UtcNow;
                    existingInventory.UpdateUserCode = userCode;
                }

                // Step 4: Create or Update serialized ProductItem
                var existingProductItem = await _context.ProductItems.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(pi => pi.SerialNumber == serialNumber && pi.BranchId == branchId && !pi.IsDeleted);

                if (existingProductItem == null)
                {
                    var newProductItem = new ProductItem
                    {
                        ProductId = productId,
                        BranchId = branchId,
                        SerialNumber = serialNumber,
                        QRCode = serialNumber,
                        Status = (type == CompassType.Entry ? ProductItemStatus.InStock : ProductItemStatus.Exited),
                        RecipientName = (type == CompassType.Exit ? recipientName : null),
                        Place = (type == CompassType.Exit ? place : null),
                        ExitDate = (type == CompassType.Exit ? exitDate : null),
                        Notes = notes,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    _context.ProductItems.Add(newProductItem);
                    createdProductItemsCount++;
                }
                else
                {
                    existingProductItem.ProductId = productId;
                    existingProductItem.Status = (type == CompassType.Entry ? ProductItemStatus.InStock : ProductItemStatus.Exited);
                    if (type == CompassType.Exit)
                    {
                        existingProductItem.RecipientName = recipientName;
                        existingProductItem.Place = place;
                        existingProductItem.ExitDate = exitDate;
                    }
                    if (!string.IsNullOrWhiteSpace(notes))
                    {
                        existingProductItem.Notes = string.IsNullOrWhiteSpace(existingProductItem.Notes)
                            ? notes
                            : $"{existingProductItem.Notes} | {notes}";
                    }
                    existingProductItem.LastUpdate = DateTime.UtcNow;
                    existingProductItem.UpdateUserCode = userCode;
                    updatedProductItemsCount++;
                }

                // Step 5: Create or Update Compass Log
                var existingCompass = await _context.Compasses.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(c => c.SerialNumber == serialNumber && c.BranchId == branchId && !c.IsDeleted);

                if (existingCompass == null)
                {
                    var newCompass = new Compass
                    {
                        BranchId = branchId,
                        SerialNumber = serialNumber,
                        ProductName = productName,
                        RecipientName = recipientName,
                        Place = place,
                        ExitDate = exitDate,
                        Type = type,
                        DepartmentId = departmentId,
                        ProductStateId = stateId,
                        Notes = notes,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    _context.Compasses.Add(newCompass);
                    importedCompassCount++;
                }
                else
                {
                    existingCompass.ProductName = productName;
                    existingCompass.RecipientName = recipientName;
                    existingCompass.Place = place;
                    existingCompass.ExitDate = exitDate;
                    existingCompass.Type = type;
                    if (departmentId.HasValue) existingCompass.DepartmentId = departmentId.Value;
                    if (stateId > 0) existingCompass.ProductStateId = stateId;
                    existingCompass.Notes = notes;
                    existingCompass.LastUpdate = DateTime.UtcNow;
                    existingCompass.UpdateUserCode = userCode;
                }
            }

            await _context.SaveChangesAsync();

            _repositoryWrapper.Compasses.InvalidateCache();
            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Inventories.InvalidateCache();
            _repositoryWrapper.ProductItems.InvalidateCache();

            string summaryMsg = $"تمت العملية بنجاح! تم تسجيل {importedCompassCount} حركة بوصلة، وإنشاء {createdProductsCount} صنف جديد بجدول المنتجات، وتسجيل {createdProductItemsCount} سيريال جديد، وتحديث {updatedProductItemsCount} جهاز قائم.";

            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = summaryMsg
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء استيراد ملف الإكسيل: {ex.Message}"
            });
        }
    }
}

