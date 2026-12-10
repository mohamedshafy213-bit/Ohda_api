using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Service_API.Extensions;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(RepositoryContext context, IConfiguration? configuration = null)
    {
        try
        {
            // Step 1: Ensure Mandatory System Infrastructure (Always executed)
            var (defaultBranch, superAdmin) = await EnsureMandatoryInfrastructureAsync(context);

            // Step 3: Check the Seed Flag (1 = Seed Data, 0 = My Data)
            var seedFlag = configuration?["SeedDemoData"] 
                        ?? configuration?["SeedData"] 
                        ?? "1";

            bool isSeedEnabled = seedFlag == "1" || seedFlag.Equals("true", StringComparison.OrdinalIgnoreCase);

            if (!isSeedEnabled)
            {
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine("==================================================");
                Console.WriteLine("[Database Mode] SeedDemoData = 0: Working with MY DATA.");
                Console.WriteLine("--> Demo records (Clients, Cars, Bookings, JobCards, etc.) are SKIPPED.");
                Console.WriteLine("--> Ready for your clean production data.");
                Console.WriteLine("==================================================");
                Console.ResetColor();
                return;
            }

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("==================================================");
            Console.WriteLine("[Database Mode] SeedDemoData = 1: Working with SEED DEMO DATA.");
            Console.WriteLine("--> Populating full workshop scenario for testing & client presentation...");
            Console.WriteLine("==================================================");
            Console.ResetColor();

            // Step 4: Populate Rich Demo Dataset for Scenario 1 & Client Presentation
            await EnsureDemoBusinessDataAsync(context, defaultBranch.Id);
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"[DatabaseSeeder Warning]: {ex.Message}");
            Console.ResetColor();
        }
    }

    private static async Task<(Branch defaultBranch, User superAdmin)> EnsureMandatoryInfrastructureAsync(RepositoryContext context)
    {
        // 1. Ensure Default Main Branch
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

        // 2. Ensure SuperAdmin User
        var hasher = new PasswordHasher<User>();
        var superAdmin = await context.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Username == "superadmin" || u.Role == UserRole.SuperAdmin);

        if (superAdmin == null)
        {
            superAdmin = new User
            {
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

        // 3. Ensure AutoCare Workshop System Pages (Clean Arabic & Proper Routing)
        var defaultPages = new List<Page>
        {
            new Page { Title = "لوحة التحكم والمؤشرات", Path = "/ohda/dashboard", Icon = "LayoutDashboard", SortOrder = 1 },
            new Page { Title = "أوامر الشغل والفواتير", Path = "/ohda/jobs", Icon = "Wrench", SortOrder = 2 },
            new Page { Title = "العملاء وسجل المركبات", Path = "/ohda/clients", Icon = "Users", SortOrder = 3 },
            new Page { Title = "عروض الأسعار والمقايسات", Path = "/ohda/estimates", Icon = "FileText", SortOrder = 4 },
            new Page { Title = "المتابعات وتذكيرات الصيانة", Path = "/ohda/reminders", Icon = "Bell", SortOrder = 5 },
            new Page { Title = "تقويم الحجوزات والرافعات", Path = "/ohda/bookings-calendar", Icon = "Calendar", SortOrder = 6 },
            new Page { Title = "إعدادات الرافعات والمواعيد", Path = "/ohda/bays-settings", Icon = "Sliders", SortOrder = 7 },
            new Page { Title = "المنتجات وقطع الغيار", Path = "/ohda/products", Icon = "Package", SortOrder = 9 },
            new Page { Title = "الخدمات وباقات الصيانة", Path = "/ohda/services", Icon = "Sparkles", SortOrder = 10 },
            new Page { Title = "فواتير المشتريات والتوريد", Path = "/ohda/purchases", Icon = "ShoppingBag", SortOrder = 11 },
            new Page { Title = "مرتجعات العملاء والموردين", Path = "/ohda/returns", Icon = "RotateCcw", SortOrder = 12 },
            new Page { Title = "المخزون وحركات الأصناف", Path = "/ohda/inventory", Icon = "Boxes", SortOrder = 13 },
            new Page { Title = "أماكن وأرفف التخزين", Path = "/ohda/warehouse-bins", Icon = "Layers", SortOrder = 14 },
            new Page { Title = "تصنيفات المخزون والخدمات", Path = "/ohda/categories", Icon = "Tags", SortOrder = 15 },
            new Page { Title = "الموردين والشركات", Path = "/ohda/suppliers", Icon = "Truck", SortOrder = 16 },
            new Page { Title = "فحص وقراءة الباركود", Path = "/ohda/scan", Icon = "QrCode", SortOrder = 17 },
            new Page { Title = "طباعة الباركود والملصقات", Path = "/ohda/barcode-print", Icon = "Printer", SortOrder = 18 },
            new Page { Title = "المالية ودرج النقدية", Path = "/ohda/finance", Icon = "Wallet", SortOrder = 19 },
            new Page { Title = "المصروفات والنثريات", Path = "/ohda/expenses", Icon = "TrendingDown", SortOrder = 20 },
            new Page { Title = "الإغلاق المالي الشهري", Path = "/ohda/month-closing", Icon = "CalendarCheck", SortOrder = 21 },
            new Page { Title = "الموظفين والرواتب والغياب", Path = "/ohda/employees", Icon = "UserCheck", SortOrder = 22 },
            new Page { Title = "المستخدمين وإدارة الصلاحيات", Path = "/ohda/users", Icon = "ShieldCheck", SortOrder = 23 },
            new Page { Title = "البيانات الأساسية والتصنيفات", Path = "/ohda/lookups", Icon = "Tag", SortOrder = 24 },
            new Page { Title = "التقارير والإحصائيات الشاملة", Path = "/ohda/reports", Icon = "BarChart3", SortOrder = 25 },
            new Page { Title = "إعدادات المركز وهوية الفرع", Path = "/ohda/settings", Icon = "Building2", SortOrder = 26 },
            new Page { Title = "إدارة الفروع (SuperAdmin)", Path = "/ohda/branches", Icon = "Building2", SortOrder = 27 },
            new Page { Title = "لوحة مؤشرات الفروع (SuperAdmin)", Path = "/ohda/branches-dashboard", Icon = "Activity", SortOrder = 28 },
            new Page { Title = "التالف وتواريخ الصلاحية", Path = "/ohda/damage", Icon = "AlertTriangle", SortOrder = 29 },
            new Page { Title = "فحص سلامة النظام", Path = "/ohda/system-health", Icon = "ShieldCheck", SortOrder = 30 }
        };

        defaultPages.AddRange(new[]
        {
            new Page { Title = "نقطة بيع المنتجات (POS)", Path = "/ohda/pos", Icon = "ShoppingCart", SortOrder = 8 },
            new Page { Title = "سجل المستخدمين", Path = "/ohda/audit-log", Icon = "ClipboardList", SortOrder = 31 }
        });

        var existingPages = await context.Pages.IgnoreQueryFilters().AsNoTracking().ToListAsync();
        var existingPaths = existingPages.Where(p => !string.IsNullOrEmpty(p.Path)).Select(p => p.Path.ToLower().Trim()).ToHashSet();
        var pagesToAdd = defaultPages.Where(p => !existingPaths.Contains(p.Path.ToLower().Trim())).ToList();

        if (pagesToAdd.Any())
        {
            await context.Pages.AddRangeAsync(pagesToAdd);
            await context.SaveChangesAsync();
        }

        // 4. Ensure SuperAdmin user page permissions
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
                    BranchId = defaultBranch.Id,
                    GrantedByUserId = superAdmin.Id
                })
                .ToList();

            if (userPermsToAdd.Any())
            {
                await context.UserPagePermissions.AddRangeAsync(userPermsToAdd);
                await context.SaveChangesAsync();
            }
        }

        // 4.b Ensure Branch Admin groups receive newly seeded branch pages (except SuperAdmin-only pages)
        if (pagesToAdd.Any())
        {
            var branchPagesAdded = pagesToAdd.Where(p => !p.Path.Contains("/branches")).ToList();
            if (branchPagesAdded.Any())
            {
                var adminGroups = await context.UserGroups.IgnoreQueryFilters()
                    .Where(g => !g.IsDeleted && (g.Name == "مدير الفرع" || g.Name == "Branch Admin" || g.Name == "Admin"))
                    .ToListAsync();
                foreach (var grp in adminGroups)
                {
                    var existingGrpPages = await context.GroupPagePermissions.IgnoreQueryFilters()
                        .Where(gp => gp.UserGroupId == grp.Id && !gp.IsDeleted)
                        .Select(gp => gp.PageId)
                        .ToListAsync();

                    var missingPerms = branchPagesAdded
                        .Where(p => !existingGrpPages.Contains(p.Id))
                        .Select(p => new GroupPagePermission
                        {
                            UserGroupId = grp.Id,
                            PageId = p.Id,
                            BranchId = grp.BranchId
                        }).ToList();

                    if (missingPerms.Any())
                    {
                        await context.GroupPagePermissions.AddRangeAsync(missingPerms);
                    }
                }
                await context.SaveChangesAsync();
            }
        }

        // 5. Ensure Standard System Lookups (Brands, Colors with color_code, Fuels, Sources, Tags)
        try
        {
            await Service_API.Controllers.LookupsController.EnsureDefaultLookupsAsync(context, defaultBranch.Id);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseSeeder Lookups Warning]: {ex.Message}");
        }

        // 4. Ensure High-Performance Database Indexes
        await EnsurePerformanceIndexesAsync(context);

        return (defaultBranch, superAdmin!);
    }

    private static async Task EnsurePerformanceIndexesAsync(RepositoryContext context)
    {
        try
        {
            var isPostgres = context.Database.IsNpgsql();
            if (isPostgres)
            {
                var indexQueries = new[]
                {
                    "CREATE INDEX IF NOT EXISTS ix_product_batches_allocation ON product_batches (product_id, quantity_remaining, expiry_date);",
                    "CREATE INDEX IF NOT EXISTS ix_product_batches_branch_product ON product_batches (branch_id, product_id, quantity_remaining);",
                    "CREATE INDEX IF NOT EXISTS ix_products_branch_deleted ON products (branch_id, is_deleted);",
                    "CREATE INDEX IF NOT EXISTS ix_products_barcode ON products (barcode);",
                    "CREATE INDEX IF NOT EXISTS ix_products_sku ON products (sku);",
                    "CREATE INDEX IF NOT EXISTS ix_products_category_id ON products (category_id);",
                    "CREATE INDEX IF NOT EXISTS ix_products_shelf ON products (default_shelf_location);",
                    "CREATE INDEX IF NOT EXISTS ix_stock_movements_product_date ON stock_movements (product_id, movement_date);",
                    "CREATE INDEX IF NOT EXISTS ix_stock_movements_branch_date ON stock_movements (branch_id, movement_date);",
                    "CREATE INDEX IF NOT EXISTS ix_warehouse_bins_dept_id ON warehouse_bins (department_id);",
                    "CREATE INDEX IF NOT EXISTS ix_warehouse_bins_code ON warehouse_bins (code);",
                    "CREATE INDEX IF NOT EXISTS ix_product_items_product_id ON product_items (product_id);",
                    "CREATE INDEX IF NOT EXISTS ix_product_items_status ON product_items (status);",
                    "CREATE INDEX IF NOT EXISTS ix_product_items_product_id_status ON product_items (product_id, status);",
                    "CREATE INDEX IF NOT EXISTS ix_product_items_bin_id ON product_items (bin_id);",
                    "CREATE INDEX IF NOT EXISTS ix_product_items_is_deleted ON product_items (is_deleted);",
                    "CREATE INDEX IF NOT EXISTS ix_pos_invoices_branch_date ON pos_invoices (branch_id, invoice_date);",
                    "CREATE INDEX IF NOT EXISTS ix_pos_invoice_items_pos_invoice_id ON pos_invoice_items (pos_invoice_id);"
                };

                foreach (var sql in indexQueries)
                {
                    try
                    {
                        await context.Database.ExecuteSqlRawAsync(sql);
                    }
                    catch
                    {
                        // Best effort - continues if table/column variations exist
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseSeeder Indexes Warning]: {ex.Message}");
        }
    }

    private static async Task EnsureDemoBusinessDataAsync(RepositoryContext context, int branchId)
    {
        var hasher = new PasswordHasher<User>();

        // 1. Ensure Standard Workshop Roles & Demo Users
        var demoUsers = new List<(string username, string name, string email, string phone, string jobTitle, UserRole role, string rawPassword)>
        {
            ("admin", "المدير العام (ورشة الصيانة)", "admin@warsha.com", "01011112222", "مدير الورشة", UserRole.Manager, "Admin@123"),
            ("cashier", "محمود حسن (الكاشير)", "cashier@warsha.com", "01022223333", "مسؤول الخزينة والكاشير", UserRole.Cashier, "Cash@123"),
            ("reception", "سارة إبراهيم (الاستقبال)", "reception@warsha.com", "01033334444", "مسؤولة الاستقبال والمواعيد", UserRole.Receptionist, "Rec@123"),
            ("technician", "الأسطى صابر (كبير الفنيين)", "saber@warsha.com", "01044445555", "كبير فنيين الميكانيكا", UserRole.Storekeeper, "Tech@123"),
            ("supervisor", "م. كريم طارق (مشرف الصالة)", "karim@warsha.com", "01055556666", "مشرف صالة الصيانة", UserRole.Supervisor, "Super@123")
        };

        foreach (var u in demoUsers)
        {
            var existingUser = await context.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Username == u.username && x.BranchId == branchId);

            if (existingUser == null)
            {
                var newUser = new User
                {
                    Username = u.username,
                    PersonName = u.name,
                    Email = u.email,
                    PhoneNumber = u.phone,
                    JobTitle = u.jobTitle,
                    Role = u.role,
                    BranchId = branchId,
                    MustChangePassword = false
                };
                newUser.PasswordHash = hasher.HashPassword(newUser, u.rawPassword);
                await context.Users.AddAsync(newUser);
                await context.SaveChangesAsync();
            }
        }

        // 1.1 Ensure Employees (لأجل الفنيين والمشرفين في جدول الموظفين)
        var employeesExist = await context.Employees.IgnoreQueryFilters().AnyAsync(e => !e.IsDeleted && e.BranchId == branchId);
        if (!employeesExist)
        {
            var sampleEmployees = new List<Employee>
            {
                new Employee
                {
                    Name = "الأسطى صابر عبد الله",
                    Phone = "01044445555",
                    JobTitle = "كبير فنيين الميكانيكا والعفشة",
                    HireDate = DateTime.UtcNow.AddMonths(-18),
                    BaseSalary = 8500m,
                    CommissionRate = 5m,
                    IsActive = true,
                    NationalId = "28910111200155",
                    Notes = "خبرة 15 سنة في محركات البنزين والعفشة وضبط الزوايا",
                    BranchId = branchId
                },
                new Employee
                {
                    Name = "م. كريم طارق حسان",
                    Phone = "01055556666",
                    JobTitle = "مشرف صالة واستقبال فني",
                    HireDate = DateTime.UtcNow.AddMonths(-12),
                    BaseSalary = 9000m,
                    CommissionRate = 2m,
                    IsActive = true,
                    NationalId = "29205121400266",
                    Notes = "مهندس ميكانيكا سيارات معتمد، مسؤول توزيع أوامر الشغل على الرافعات",
                    BranchId = branchId
                },
                new Employee
                {
                    Name = "أحمد مسعود (كهربائي)",
                    Phone = "01077778888",
                    JobTitle = "فني كهرباء وتكييف سيارات",
                    HireDate = DateTime.UtcNow.AddMonths(-8),
                    BaseSalary = 7500m,
                    CommissionRate = 4m,
                    IsActive = true,
                    NationalId = "29508201500377",
                    Notes = "متخصص في أجهزة فحص الأعطال (OBD) وشحن دورات التكييف",
                    BranchId = branchId
                }
            };
            await context.Employees.AddRangeAsync(sampleEmployees);
            await context.SaveChangesAsync();
        }

        // 2. Ensure Workshop Services
        var servicesExist = await context.WorkshopServices.IgnoreQueryFilters().AnyAsync(s => !s.IsDeleted && s.BranchId == branchId);
        if (!servicesExist)
        {
            var sampleServices = new List<WorkshopService>
            {
                new WorkshopService
                {
                    Name = "صيانة دورية - تغيير زيت وفلتر المحرك",
                    Category = "ميكانيكا",
                    Price = 150m,
                    EstimatedDurationMinutes = 30,
                    Description = "تفريغ الزيت القديم، استبدال فلتر الزيت، تزويد الزيت الجديد، وفحص مستويات السوائل",
                    RepeatIntervalKm = 10000,
                    RepeatIntervalMonths = 6,
                    BranchId = branchId
                },
                new WorkshopService
                {
                    Name = "فحص وتغيير تيل الفرامل (أمامي / خلفي)",
                    Category = "ميكانيكا",
                    Price = 250m,
                    EstimatedDurationMinutes = 45,
                    Description = "فك العجلات، فحص الطنابير، تنظيف الكاليبيرات، وتركيب تيل فرامل أصلي مع ضبط الرجلاش",
                    RepeatIntervalKm = 30000,
                    RepeatIntervalMonths = 12,
                    BranchId = branchId
                },
                new WorkshopService
                {
                    Name = "ضبط زوايا وترصيص 4 عجلات كمبيوتر 3D",
                    Category = "ميكانيكا",
                    Price = 300m,
                    EstimatedDurationMinutes = 35,
                    Description = "فحص العفشة، ترصيص ليزر، وضبط زوايا كمبيوتر 3D",
                    RepeatIntervalKm = 15000,
                    RepeatIntervalMonths = 6,
                    BranchId = branchId
                },
                new WorkshopService
                {
                    Name = "شحن وتفريغ دورة تكييف (فريون R134a)",
                    Category = "كهرباء",
                    Price = 500m,
                    EstimatedDurationMinutes = 45,
                    Description = "اختبار تسريب الدورة، شفط رطوبة، وشحن فريون أمريكي مع زيت الكمبروسر",
                    RepeatIntervalMonths = 12,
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
                    Name = "أعمال خارجية",
                    Category = "أعمال خارجية",
                    Price = 0m,
                    EstimatedDurationMinutes = 30,
                    Description = "أعمال خارجية منفذة لدى مخارط أو ورش متخصصة (خراطة طنابير، كبس جلب، مخرطة، إلخ)",
                    BranchId = branchId
                }
            };
            await context.WorkshopServices.AddRangeAsync(sampleServices);
            await context.SaveChangesAsync();
        }
        else
        {
            // Ensure "أعمال خارجية" service exists for the branch
            var hasOutwork = await context.WorkshopServices.IgnoreQueryFilters().AnyAsync(s => !s.IsDeleted && s.BranchId == branchId && (s.Name == "أعمال خارجية" || s.Category == "أعمال خارجية"));
            if (!hasOutwork)
            {
                context.WorkshopServices.Add(new WorkshopService
                {
                    Name = "أعمال خارجية",
                    Category = "أعمال خارجية",
                    Price = 0m,
                    EstimatedDurationMinutes = 30,
                    Description = "أعمال خارجية منفذة لدى مخارط أو ورش متخصصة (خراطة طنابير، كبس جلب، مخرطة، إلخ)",
                    BranchId = branchId
                });
                await context.SaveChangesAsync();
            }
        }

        // 3. Ensure Categories & Products
        var categoriesExist = await context.Categories.IgnoreQueryFilters().AnyAsync(c => !c.IsDeleted && c.BranchId == branchId);
        if (!categoriesExist)
        {
            var cats = new List<Category>
            {
                new Category { Name = "زيوت وسوائل", Description = "زيوت المحرك وسوائل الفرامل والتبريد", BranchId = branchId },
                new Category { Name = "فلاتر", Description = "فلاتر الزيت، الهواء، التكييف، والبنزين", BranchId = branchId },
                new Category { Name = "قطع غيار ميكانيكا", Description = "تيل الفرامل، بوجيهات، سيور، ومساعدين", BranchId = branchId },
                new Category { Name = "مواد العناية والغسيل", Description = "شامبو، ملمعات، فواحات، معطرات، واكس", BranchId = branchId }
            };
            await context.Categories.AddRangeAsync(cats);
            await context.SaveChangesAsync();

            var oilCat = cats.First(c => c.Name == "زيوت وسوائل");
            var fltCat = cats.First(c => c.Name == "فلاتر");
            var brkCat = cats.First(c => c.Name == "قطع غيار ميكانيكا");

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
                    Name = "طقم تيل فرامل أمامي بوش (سيراميك)",
                    SKU = "BRK-BSH-01",
                    Barcode = "622100100103",
                    CategoryId = brkCat.Id,
                    Unit = "طقم",
                    PurchasePrice = 450m,
                    UnitPrice = 650m,
                    CurrentQuantity = 12m,
                    MinQuantity = 3m,
                    BranchId = branchId
                }
            };
            await context.Products.AddRangeAsync(sampleProducts);
            await context.SaveChangesAsync();
        }

        // 4. Ensure Workshop Bays (رافعات وخطوط الخدمة)
        var baysExist = await context.Bays.IgnoreQueryFilters().AnyAsync(b => !b.IsDeleted && b.BranchId == branchId);
        if (!baysExist)
        {
            var bays = new List<Bay>
            {
                new Bay { Name = "رافعة 1 - صيانة سريعة وزيوت (2-Post Lift)", IsActive = true, SortOrder = 1, Notes = "مخصصة لتغيير الزيوت والصيانة الخفيفة حتى 4 طن", BranchId = branchId },
                new Bay { Name = "رافعة 2 - فرامل وميكانيكا ثقيلة (4-Post Lift)", IsActive = true, SortOrder = 2, Notes = "مجهزة بعدة فرامل هيدروليكية كاملة", BranchId = branchId },
                new Bay { Name = "حارة 3 - ضبط زوايا كمبيوتر 3D وكاوتش", IsActive = true, SortOrder = 3, Notes = "جهاز ضبط زوايا ليزر وكاميرات ثلاثية الأبعاد", BranchId = branchId },
                new Bay { Name = "حارة 4 - غسيل كيماوي وتلميع نانو سيراميك", IsActive = true, SortOrder = 4, Notes = "منطقة رطبة مزودة بمضخة ضغط عالي وبخار", BranchId = branchId }
            };
            await context.Bays.AddRangeAsync(bays);
            await context.SaveChangesAsync();
        }

        // 5. Ensure Financial Accounts & Cash Drawer
        var accountsExist = await context.FinancialAccounts.IgnoreQueryFilters().AnyAsync(a => !a.IsDeleted && a.BranchId == branchId);
        if (!accountsExist)
        {
            var accounts = new List<FinancialAccount>
            {
                new FinancialAccount { Name = "درج الكاش والخزينة الرئيسية", AccountType = FinancialAccountType.CashBox, AccountNumber = "CASH-MAIN-01", CurrentBalance = 15000m, IsActive = true, Notes = "الخزينة النقدية الرئيسية لاستلام مدفوعات العملاء", BranchId = branchId },
                new FinancialAccount { Name = "فودافون كاش ومحافظ إلكترونية", AccountType = FinancialAccountType.CashBox, AccountNumber = "01099887766", CurrentBalance = 4300m, IsActive = true, Notes = "محفظة استقبال المدفوعات السريعة إنستاباي وفودافون كاش", BranchId = branchId }
            };
            await context.FinancialAccounts.AddRangeAsync(accounts);
            await context.SaveChangesAsync();

            var mainBox = accounts.First(a => a.Name.Contains("الكاش"));
            var drawerExist = await context.DailyClosings.IgnoreQueryFilters().AnyAsync(d => d.Status == CashDrawerStatus.Open && d.BranchId == branchId);
            if (!drawerExist)
            {
                await context.DailyClosings.AddAsync(new DailyClosing
                {
                    ClosingDate = DateTime.UtcNow.Date,
                    AccountId = mainBox.Id,
                    Status = CashDrawerStatus.Open,
                    OpenedAt = DateTime.UtcNow.Date.AddHours(8),
                    OpenedByUserName = "محمود حسن (الكاشير)",
                    OpeningBalance = 1500m,
                    TotalCashIn = 1870m,
                    TotalCashOut = 350m,
                    ExpectedCash = 3020m,
                    ActualCash = 3020m,
                    Difference = 0m,
                    Notes = "بداية وردية العمل اليومية - تم فتح الدرج برصيد 1500 ج.م فكة نقدية",
                    BranchId = branchId
                });
                await context.SaveChangesAsync();
            }
        }

        // 6. Ensure Clients & Vehicles Fleet
        Client? client1 = null;
        Client? client2 = null;
        Vehicle? vehicle1 = null;
        Vehicle? vehicle2 = null;

        var clientsExist = await context.Clients.IgnoreQueryFilters().AnyAsync(c => !c.IsDeleted && c.BranchId == branchId);
        if (!clientsExist)
        {
            client1 = new Client
            {
                Name = "طارق عبد العزيز رضوان",
                Phone = "01012345678",
                Email = "tarek.radwan@gmail.com",
                Address = "المعادي - القاهرة",
                Type = ClientType.Individual,
                CurrentBalance = 0m,
                Notes = "عميل مميز - صيانة دورية كل 10 آلاف كم",
                BranchId = branchId
            };
            client2 = new Client
            {
                Name = "أحمد الشناوي السيد",
                Phone = "01123456789",
                Email = "ahmed.shennawy@hotmail.com",
                Address = "التجمع الخامس - القاهرة الجديدة",
                Type = ClientType.Individual,
                CurrentBalance = 900m,
                Notes = "متابعة تيل فرامل وتغيير طنابير",
                BranchId = branchId
            };
            var client3 = new Client
            {
                Name = "شركة البراق للنقل والخدمات",
                Phone = "01098765432",
                Email = "fleet@alburaq.com",
                Address = "المنطقة الصناعية - العبور",
                Type = ClientType.Company,
                CreditLimit = 25000m,
                CurrentBalance = 4200m,
                Notes = "أسطول سيارات تجارية - دفع شهري آجل",
                BranchId = branchId
            };

            await context.Clients.AddRangeAsync(new[] { client1, client2, client3 });
            await context.SaveChangesAsync();

            vehicle1 = new Vehicle
            {
                ClientId = client1.Id,
                PlateNumber = "أ ب ج 1234",
                Brand = "Toyota",
                Model = "Corolla",
                Year = 2022,
                Color = "فضي ميتاليك",
                CurrentMileage = 65000,
                VIN = "NZE141-892341",
                FuelType = "بنزين 92/95",
                Notes = "السيارة بحالة الوكالة - غيار زيت شل 5W-40",
                BranchId = branchId
            };
            vehicle2 = new Vehicle
            {
                ClientId = client2.Id,
                PlateNumber = "س ص ع 5678",
                Brand = "Hyundai",
                Model = "Elantra CN7",
                Year = 2023,
                Color = "رمادي كربوني",
                CurrentMileage = 38000,
                VIN = "KMHD841-554210",
                FuelType = "بنزين 95",
                Notes = "فحص دوري للفرامل والعفشة",
                BranchId = branchId
            };
            var vehicle3 = new Vehicle
            {
                ClientId = client3.Id,
                PlateNumber = "د ر و 9012",
                Brand = "Kia",
                Model = "Cerato",
                Year = 2021,
                Color = "أبيض لؤلؤي",
                CurrentMileage = 92000,
                VIN = "KNAFE41-112398",
                FuelType = "بنزين 92",
                Notes = "صيانة عفشة ومساعدين أمامية",
                BranchId = branchId
            };

            await context.Vehicles.AddRangeAsync(new[] { vehicle1, vehicle2, vehicle3 });
            await context.SaveChangesAsync();
        }
        else
        {
            var existingClients = await context.Clients.IgnoreQueryFilters().Where(c => !c.IsDeleted && c.BranchId == branchId).Take(2).ToListAsync();
            client1 = existingClients.FirstOrDefault();
            client2 = existingClients.Skip(1).FirstOrDefault();

            var existingVehicles = await context.Vehicles.IgnoreQueryFilters().Where(v => !v.IsDeleted && v.BranchId == branchId).Take(2).ToListAsync();
            vehicle1 = existingVehicles.FirstOrDefault();
            vehicle2 = existingVehicles.Skip(1).FirstOrDefault();
        }

        // 7. Ensure Today's Booking (جاهز للتحويل في لوحة الاستقبال)
        var bookingsExist = await context.Bookings.IgnoreQueryFilters().AnyAsync(b => !b.IsDeleted && b.BranchId == branchId);
        var firstBay = await context.Bays.IgnoreQueryFilters().FirstOrDefaultAsync(b => !b.IsDeleted && b.BranchId == branchId);
        var oilService = await context.WorkshopServices.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Name.Contains("زيت وفلتر") && !s.IsDeleted && s.BranchId == branchId);

        if (!bookingsExist && client1 != null && vehicle1 != null && firstBay != null && oilService != null)
        {
            var todayBooking = new Booking
            {
                BookingNumber = "BKG-2026-001",
                ClientId = client1.Id,
                VehicleId = vehicle1.Id,
                BayId = firstBay.Id,
                BookingDate = DateTime.UtcNow.Date,
                StartTime = new TimeSpan(11, 0, 0),
                EndTime = new TimeSpan(11, 45, 0),
                DurationMinutes = 45,
                Status = BookingStatus.Confirmed,
                Notes = "حجز صيانة دورية 60 ألف كم - فحص شامل مع غيار زيت وفلتر",
                Source = BookingSource.Phone,
                BranchId = branchId
            };
            await context.Bookings.AddAsync(todayBooking);
            await context.SaveChangesAsync();

            await context.BookingServices.AddAsync(new BookingService
            {
                BookingId = todayBooking.Id,
                WorkshopServiceId = oilService.Id,
                Price = oilService.Price,
                EstimatedDurationMinutes = oilService.EstimatedDurationMinutes,
                BranchId = branchId
            });
            await context.SaveChangesAsync();
        }

        // 8. Ensure Live Job Cards (أوامر الشغل: قيد العمل ومسدد)
        var jobCardsExist = await context.JobCards.IgnoreQueryFilters().AnyAsync(jc => !jc.IsDeleted && jc.BranchId == branchId);
        if (!jobCardsExist && client1 != null && vehicle1 != null)
        {
            // A) Job Card 1: Active In Progress (أمر شغل قيد التنفيذ)
            var activeJob = new JobCard
            {
                JobNumber = "JOB-2026-001",
                ClientId = client2?.Id ?? client1.Id,
                VehicleId = vehicle2?.Id ?? vehicle1.Id,
                CustomerName = client2?.Name ?? "أحمد الشناوي",
                CustomerPhone = client2?.Phone ?? "01123456789",
                CarPlate = vehicle2?.PlateNumber ?? "س ص ع 5678",
                CarModel = vehicle2 != null ? $"{vehicle2.Brand} {vehicle2.Model}" : "Hyundai Elantra",
                Odometer = 38000,
                Status = JobCardStatus.Open,
                SubTotal = 900m,
                TotalAmount = 900m,
                PaidAmount = 0m,
                RemainingBalance = 900m,
                Notes = "صوت احتكاك في الفرامل - جاري فك وتركيب تيل فرامل جديد",
                UserName = "الأسطى صابر",
                BranchId = branchId
            };
            await context.JobCards.AddAsync(activeJob);
            await context.SaveChangesAsync();

            // B) Job Card 2: Completed & Paid (أمر شغل مسدد نقداً مع فاتورة)
            var paidJob = new JobCard
            {
                JobNumber = "JOB-2026-002",
                ClientId = client1.Id,
                VehicleId = vehicle1.Id,
                CustomerName = client1.Name,
                CustomerPhone = client1.Phone,
                CarPlate = vehicle1.PlateNumber,
                CarModel = $"{vehicle1.Brand} {vehicle1.Model}",
                Odometer = 65000,
                Status = JobCardStatus.Paid,
                SubTotal = 1870m,
                TotalAmount = 1870m,
                PaidAmount = 1870m,
                RemainingBalance = 0m,
                PaymentMethod = PaymentMethod.Cash,
                IsStockDeducted = true,
                ClosedDate = DateTime.UtcNow.AddHours(-1),
                Notes = "صيانة دورية كاملة - تم تغيير الزيت والفلتر وضبط الزوايا واستلام الحساب نقدياً",
                UserName = "محمود حسن (الكاشير)",
                BranchId = branchId
            };
            await context.JobCards.AddAsync(paidJob);
            await context.SaveChangesAsync();

            // Add JobCardPayment record for cash flow integrity
            await context.JobCardPayments.AddAsync(new JobCardPayment
            {
                JobCardId = paidJob.Id,
                Amount = 1870m,
                PaymentMethod = PaymentMethod.Cash,
                PaymentDate = DateTime.UtcNow.AddHours(-1),
                Reference = "RCP-2026-001",
                Notes = "سداد نقدي عند استلام السيارة من الورشة",
                UserName = "محمود حسن (الكاشير)",
                BranchId = branchId
            });
            await context.SaveChangesAsync();
        }

        // 9. Ensure Estimate / Quotation (مقايسة أسعار معتمدة)
        var estimatesExist = await context.Estimates.IgnoreQueryFilters().AnyAsync(e => !e.IsDeleted && e.BranchId == branchId);
        if (!estimatesExist && client1 != null && vehicle1 != null)
        {
            var sampleEstimate = new Estimate
            {
                EstimateNumber = "EST-2026-001",
                ClientId = client1.Id,
                VehicleId = vehicle1.Id,
                Status = EstimateStatus.Approved,
                ValidUntil = DateTime.UtcNow.AddDays(7),
                SubTotal = 3800m,
                TotalAmount = 3800m,
                Notes = "مقايسة مبدئية لتجديد مساعدين العفشة الأمامية وفحص الباور",
                UserName = "كابتن شريف عادل",
                BranchId = branchId
            };
            await context.Estimates.AddAsync(sampleEstimate);
            await context.SaveChangesAsync();
        }

        // 10. Ensure Service Reminder (تذكير صيانة قادم)
        var remindersExist = await context.ServiceReminders.IgnoreQueryFilters().AnyAsync(sr => sr.BranchId == branchId);
        if (!remindersExist && client1 != null && vehicle1 != null && oilService != null)
        {
            await context.ServiceReminders.AddAsync(new ServiceReminder
            {
                ClientId = client1.Id,
                VehicleId = vehicle1.Id,
                WorkshopServiceId = oilService.Id,
                DueDate = DateTime.UtcNow.AddMonths(2),
                DueMileage = 75000,
                Status = ReminderStatus.Pending,
                BranchId = branchId
            });
            await context.SaveChangesAsync();
        }

        // 11. Ensure Operational Expense (مصروف تشغيلي لليوم)
        var expensesExist = await context.Expenses.IgnoreQueryFilters().AnyAsync(e => !e.IsDeleted && e.BranchId == branchId);
        if (!expensesExist)
        {
            await context.Expenses.AddAsync(new Expense
            {
                ExpenseType = ExpenseType.Electricity,
                Amount = 350m,
                PaymentMethod = PaymentMethod.Cash,
                Notes = "سداد فاتورة كهرباء وخدمات ونظافة المركز اليومية",
                BranchId = branchId
            });
            await context.SaveChangesAsync();
        }
    }
}
