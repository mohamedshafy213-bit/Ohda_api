using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Service_API.Extensions;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(RepositoryContext context)
    {
        try
        {
            // 1. PostgreSQL specific sequence alignment
            if (context.Database.IsNpgsql())
            {
                try
                {
                    await context.Database.ExecuteSqlRawAsync(
                        "SELECT setval(pg_get_serial_sequence('branches', 'id'), COALESCE((SELECT MAX(id) FROM branches), 1));"
                    );
                }
                catch { /* ignore */ }
            }

            // 2. Ensure Default Main Branch
            var defaultBranch = await context.Branches.IgnoreQueryFilters()
                .FirstOrDefaultAsync(b => b.Id == 1 || b.Code == "MAIN");

            if (defaultBranch == null)
            {
                defaultBranch = new Branch
                {
                    Name = "مركز الصيانة والعناية بالسيارات",
                    Code = "MAIN",
                    IndustryTemplate = "AutoRepairWorkshop",
                    DefaultLanguage = "ar",
                    Currency = "EGP",
                    TimeZone = "Africa/Cairo",
                    CreatedDate = DateTime.UtcNow,
                    MaxUsers = 100,
                    MaxProducts = 100000,
                    MaxStorageMB = 51200,
                    IsActive = true,
                    ContactName = "مدير المركز",
                    ContactEmail = "workshop@warsha.com",
                    ContactPhone = "+201000000000"
                };
                await context.Branches.AddAsync(defaultBranch);
                await context.SaveChangesAsync();
            }
            else
            {
                defaultBranch.Currency = "EGP";
                defaultBranch.TimeZone = "Africa/Cairo";
                defaultBranch.IndustryTemplate = "AutoRepairWorkshop";
                await context.SaveChangesAsync();
            }

            // 3. Ensure SuperAdmin User
            var hasher = new PasswordHasher<User>();
            var superAdmin = await context.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Username == "superadmin" || u.Role == UserRole.SuperAdmin || u.Id == 1);

            if (superAdmin == null)
            {
                superAdmin = new User
                {
                    Id = 1,
                    Username = "superadmin",
                    Email = "superadmin@warsha.com",
                    Role = UserRole.SuperAdmin,
                    PersonName = "مدير النظام (Owner/Admin)",
                    PhoneNumber = "01000000000",
                    JobTitle = "مدير المركز",
                    BranchId = null,
                    UserGroupId = null,
                    MustChangePassword = false
                };
                superAdmin.PasswordHash = hasher.HashPassword(superAdmin, "P@ssw0rd");
                await context.Users.AddAsync(superAdmin);
                await context.SaveChangesAsync();
            }
            else
            {
                superAdmin.Role = UserRole.SuperAdmin;
                superAdmin.BranchId = null;
                superAdmin.UserGroupId = null;
                await context.SaveChangesAsync();
            }

            // 4. Ensure System Pages (Single Batch Query)
            var defaultPages = new List<Page>
            {
                new Page { Title = "Dashboard", Path = "/dashboard", Icon = "LayoutDashboard", SortOrder = 1 },
                new Page { Title = "Products", Path = "/products", Icon = "Package", SortOrder = 2 },
                new Page { Title = "Inventory", Path = "/inventory", Icon = "Boxes", SortOrder = 3 },
                new Page { Title = "Exit Requests", Path = "/exit-requests", Icon = "ArrowUpRight", SortOrder = 4 },
                new Page { Title = "Entry Requests", Path = "/entry-requests", Icon = "ArrowDownLeft", SortOrder = 5 },
                new Page { Title = "Barcode Scan", Path = "/scan", Icon = "QrCode", SortOrder = 6 },
                new Page { Title = "Categories", Path = "/categories", Icon = "Tags", SortOrder = 7 },
                new Page { Title = "Suppliers", Path = "/suppliers", Icon = "Truck", SortOrder = 8 },
                new Page { Title = "Users & Permissions", Path = "/users", Icon = "Users", SortOrder = 9 },
                new Page { Title = "Compass Log", Path = "/compass", Icon = "explore", SortOrder = 10 },
                new Page { Title = "Departments", Path = "/departments", Icon = "Building", SortOrder = 11 },
                new Page { Title = "Product States", Path = "/product-states", Icon = "Activity", SortOrder = 12 },
                new Page { Title = "Acceptance Settings", Path = "/approval-config", Icon = "Settings", SortOrder = 13 },
                new Page { Title = "إدارة الفروع (Branches)", Path = "/branches", Icon = "Building2", SortOrder = 14 },
                new Page { Title = "لوحة مؤشرات الفروع (Branches Dashboard)", Path = "/branches-dashboard", Icon = "Activity", SortOrder = 15 },
                new Page { Title = "أماكن وأرفف التخزين", Path = "/warehouse-bins", Icon = "Layers", SortOrder = 16 },
                new Page { Title = "طباعة الباركود والملصقات", Path = "/barcode-print", Icon = "Printer", SortOrder = 17 },
                new Page { Title = "مركز التصديقات والاعتمادات", Path = "/acceptance", Icon = "CheckCheck", SortOrder = 18 },
                new Page { Title = "الأصناف غير المتتبعة", Path = "/untracked-items", Icon = "MousePointerClick", SortOrder = 19 },
                new Page { Title = "الحزم والتشكيلات", Path = "/packages", Icon = "PackageOpen", SortOrder = 20 },
                new Page { Title = "إدخال عهدة سابقة (Compass Initial Entry)", Path = "/compass/initial-entry", Icon = "PlusCircle", SortOrder = 21 },
                new Page { Title = "صلاحية حذف من البوصلة (Compass Delete)", Path = "/compass/delete", Icon = "Trash2", SortOrder = 22 }
            };

            // Clean up deprecated / erroneous pages from Pages table
            var erroneousPages = await context.Pages.IgnoreQueryFilters()
                .Where(p => !p.IsDeleted && p.Path.Contains("untracked-products"))
                .ToListAsync();

            if (erroneousPages.Any())
            {
                foreach (var ep in erroneousPages)
                {
                    ep.IsDeleted = true;
                    ep.DeleteDate = DateTime.UtcNow;
                }
                await context.SaveChangesAsync();
            }

            // Un-delete / revive compass permission pages if they were previously marked deleted
            var revivedPages = await context.Pages.IgnoreQueryFilters()
                .Where(p => p.IsDeleted && (p.Path == "/compass/initial-entry" || p.Path == "/compass/delete"))
                .ToListAsync();
            if (revivedPages.Any())
            {
                foreach (var rp in revivedPages)
                {
                    rp.IsDeleted = false;
                    rp.DeleteDate = null;
                }
                await context.SaveChangesAsync();
            }

            var existingPages = await context.Pages.IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync();

            var existingPaths = existingPages
                .Where(p => !string.IsNullOrEmpty(p.Path))
                .Select(p => p.Path.ToLower().Trim())
                .ToHashSet();

            var pagesToAdd = defaultPages
                .Where(p => !existingPaths.Contains(p.Path.ToLower().Trim()))
                .ToList();

            if (pagesToAdd.Any())
            {
                await context.Pages.AddRangeAsync(pagesToAdd);
                await context.SaveChangesAsync();
            }

            // 5. Ensure SuperAdmin has user page permissions for all active pages
            var allActivePages = await context.Pages.IgnoreQueryFilters().AsNoTracking().Where(p => !p.IsDeleted).ToListAsync();
            if (superAdmin != null && allActivePages.Any())
            {
                var existingUserPermPageIds = await context.UserPagePermissions.IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(up => up.UserId == superAdmin.Id && !up.IsDeleted)
                    .Select(up => up.PageId)
                    .ToListAsync();

                var userPermsToAdd = allActivePages
                    .Where(p => !existingUserPermPageIds.Contains(p.Id))
                    .Select(p => new UserPagePermission
                    {
                        UserId = superAdmin.Id,
                        PageId = p.Id,
                        BranchId = defaultBranch?.Id ?? 1,
                        GrantedByUserId = superAdmin.Id
                    })
                    .ToList();

                if (userPermsToAdd.Any())
                {
                    await context.UserPagePermissions.AddRangeAsync(userPermsToAdd);
                    await context.SaveChangesAsync();
                }
            }

            // 6. Ensure Default Workshop Categories & Sample Products
            int branchId = defaultBranch?.Id ?? 1;
            var categoriesExist = await context.Categories.IgnoreQueryFilters().AnyAsync(c => !c.IsDeleted && c.BranchId == branchId);
            if (!categoriesExist)
            {
                var cats = new List<Category>
                {
                    new Category { Name = "زيوت وسوائل", Description = "زيوت المحرك، سوائل الفرامل، مياه التبريد، وزيت الفتيس", BranchId = branchId },
                    new Category { Name = "فلاتر", Description = "فلاتر الزيت، الهواء، التكييف، والبنزين", BranchId = branchId },
                    new Category { Name = "إطارات وبطاريات", Description = "إطارات السيارات والبطاريات بمختلف المقاسات", BranchId = branchId },
                    new Category { Name = "قطع غيار ميكانيكا", Description = "تيل الفرامل، بوجيهات، سيور، مساعدين، طلمبات", BranchId = branchId },
                    new Category { Name = "قطع غيار كهرباء", Description = "لمبات، فيوزات، حساسات، دينامو، ومارش", BranchId = branchId },
                    new Category { Name = "مواد العناية والغسيل", Description = "شامبو، ملمعات، فواحات، معطرات، واكس", BranchId = branchId },
                    new Category { Name = "عدد وأدوات", Description = "مفاتيح، رافعات، كمبروسر، وأدوات الورشة", BranchId = branchId }
                };
                await context.Categories.AddRangeAsync(cats);
                await context.SaveChangesAsync();

                var oilCat = cats.First(c => c.Name == "زيوت وسوائل");
                var fltCat = cats.First(c => c.Name == "فلاتر");
                var brkCat = cats.First(c => c.Name == "قطع غيار ميكانيكا");
                var careCat = cats.First(c => c.Name == "مواد العناية والغسيل");

                var sampleProducts = new List<Product>
                {
                    new Product
                    {
                        Name = "زيت شل هيلكس الترا 5W-40 (4 لتر)",
                        SKU = "OIL-SHL-5W40",
                        Barcode = "622100100101",
                        CategoryId = oilCat.Id,
                        Unit = "جالون",
                        PurchasePrice = 950m,
                        UnitPrice = 1200m,
                        CurrentQuantity = 25m,
                        MinQuantity = 5m,
                        BranchId = branchId
                    },
                    new Product
                    {
                        Name = "فلتر زيت تويوتا أصلي",
                        SKU = "FLT-TOY-01",
                        Barcode = "622100100102",
                        CategoryId = fltCat.Id,
                        Unit = "قطعة",
                        PurchasePrice = 150m,
                        UnitPrice = 220m,
                        CurrentQuantity = 18m,
                        MinQuantity = 4m,
                        BranchId = branchId
                    },
                    new Product
                    {
                        Name = "تيل فرامل أمامي كيا سيراتو",
                        SKU = "BRK-KIA-FR",
                        Barcode = "622100100103",
                        CategoryId = brkCat.Id,
                        Unit = "طقم",
                        PurchasePrice = 450m,
                        UnitPrice = 650m,
                        CurrentQuantity = 6m,
                        MinQuantity = 2m,
                        BranchId = branchId
                    },
                    new Product
                    {
                        Name = "شامبو غسيل سيارات مركز مع واكس (5 لتر)",
                        SKU = "CAR-SHM-5L",
                        Barcode = "622100100104",
                        CategoryId = careCat.Id,
                        Unit = "عبوة",
                        PurchasePrice = 120m,
                        UnitPrice = 180m,
                        CurrentQuantity = 12m,
                        MinQuantity = 3m,
                        BranchId = branchId
                    }
                };

                await context.Products.AddRangeAsync(sampleProducts);
                await context.SaveChangesAsync();

                foreach (var p in sampleProducts)
                {
                    await context.Inventories.AddAsync(new Inventory
                    {
                        ProductId = p.Id,
                        Quantity = (int)p.CurrentQuantity,
                        MinStock = (int)p.MinQuantity,
                        MaxStock = 500,
                        BranchId = branchId
                    });

                    await context.StockMovements.AddAsync(new StockMovement
                    {
                        ProductId = p.Id,
                        BranchId = branchId,
                        MovementType = StockMovementType.PurchaseIn,
                        Quantity = p.CurrentQuantity,
                        QuantityBefore = 0,
                        QuantityAfter = p.CurrentQuantity,
                        CostPrice = p.PurchasePrice,
                        UnitPrice = p.UnitPrice,
                        Reference = "رصيد افتتاحي أولي للورشة",
                        MovementDate = DateTime.UtcNow,
                        UserName = "SuperAdmin"
                    });
                }
                await context.SaveChangesAsync();
            }

            // 7. Ensure Default Workshop Services (Price List)
            var servicesExist = await context.WorkshopServices.IgnoreQueryFilters().AnyAsync(s => !s.IsDeleted && s.BranchId == branchId);
            if (!servicesExist)
            {
                var oilProduct = await context.Products.FirstOrDefaultAsync(p => p.SKU == "OIL-SHL-5W40" && !p.IsDeleted);
                var filterProduct = await context.Products.FirstOrDefaultAsync(p => p.SKU == "FLT-TOY-01" && !p.IsDeleted);

                var sampleServices = new List<WorkshopService>
                {
                    new WorkshopService
                    {
                        Name = "تغيير زيت وفلتر (شامل المصنعية)",
                        Category = "تغيير زيوت وسوائل",
                        Price = 150m,
                        EstimatedDurationMinutes = 25,
                        Description = "تغيير زيت المحرك وفلتر الزيت وفحص سوائل السيارة بالكامل",
                        BranchId = branchId,
                        ConsumedProducts = (oilProduct != null && filterProduct != null) ? new List<WorkshopServiceConsumption>
                        {
                            new WorkshopServiceConsumption { ProductId = oilProduct.Id, Quantity = 1m, Notes = "جالون 4 لتر زيت شل", BranchId = branchId },
                            new WorkshopServiceConsumption { ProductId = filterProduct.Id, Quantity = 1m, Notes = "فلتر زيت أصلي", BranchId = branchId }
                        } : new List<WorkshopServiceConsumption>()
                    },
                    new WorkshopService
                    {
                        Name = "تغيير تيل فرامل أمامي",
                        Category = "ميكانيكا",
                        Price = 250m,
                        EstimatedDurationMinutes = 40,
                        Description = "فك وتنظيف الطنابير وتركيب تيل الفرامل الجديد وتجربة الفرامل",
                        BranchId = branchId
                    },
                    new WorkshopService
                    {
                        Name = "فحص كمبيوتر وكشف أعطال كامل",
                        Category = "كهرباء",
                        Price = 350m,
                        EstimatedDurationMinutes = 20,
                        Description = "كشف أجهزة وكمبيوتر السيارة ومسح سجل الأعطال واختبار الحساسات",
                        BranchId = branchId
                    },
                    new WorkshopService
                    {
                        Name = "شحن وتفريغ دورة تكييف (فريون R134a)",
                        Category = "كهرباء",
                        Price = 500m,
                        EstimatedDurationMinutes = 45,
                        Description = "اختبار تسريب الدورة، شفط رطوبة، وشحن فريون أمريكي مع زيت الكمبروسر",
                        BranchId = branchId
                    },
                    new WorkshopService
                    {
                        Name = "غسيل سيارة فابريكة وتلميع داخلي وخارجي",
                        Category = "غسيل وتلميع",
                        Price = 350m,
                        EstimatedDurationMinutes = 50,
                        Description = "غسيل خارجي بالرغوة والواكس، تنظيف فرش بالبخار، وتلميع التابلوه والكاوتش",
                        BranchId = branchId
                    },
                    new WorkshopService
                    {
                        Name = "تلميع فوانيس أمامية بالبخار والبوليمر",
                        Category = "غسيل وتلميع",
                        Price = 200m,
                        EstimatedDurationMinutes = 30,
                        Description = "إزالة الاصفرار والخدوش من الفوانيس وإعادة الشفافية بطبقة بوليمر نانو",
                        BranchId = branchId
                    },
                    new WorkshopService
                    {
                        Name = "ضبط زوايا وترصيص 4 عجلات",
                        Category = "ميكانيكا",
                        Price = 300m,
                        EstimatedDurationMinutes = 35,
                        Description = "فحص العفشة، ترصيص ليزر، وضبط زوايا كمبيوتر 3D",
                        BranchId = branchId
                    }
                };

                await context.WorkshopServices.AddRangeAsync(sampleServices);
                await context.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseSeeder Warning] Seeding encountered non-fatal error: {ex.Message}");
        }
    }
}
