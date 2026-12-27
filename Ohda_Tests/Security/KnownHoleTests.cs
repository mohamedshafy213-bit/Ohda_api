using System.Text.Json;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Service_API.Helpers;
using Xunit.Abstractions;

namespace Ohda_Tests.Security;

/// <summary>One test per attack found in the audit. Each asserts the secure behaviour, so it is red until its fix lands.</summary>
public class KnownHoleTests(IsolationFixture api, ITestOutputHelper output) : IClassFixture<IsolationFixture>
{
    private static readonly Target A = IsolationFixture.A, B = IsolationFixture.B, Main = IsolationFixture.Main;

    private async Task<Reply> Call(string method, string url, string? token, object? body = null, int? header = null)
    {
        var r = await api.Send(method, url, token, body == null ? null : IsolationFixture.Json(body), header);
        var line = $"{method} {url} -> {r.Status} {(url.Contains("login") ? (r.Ok ? "(logged in)" : r.Text) : r.Text.Length > 300 ? r.Text[..300] : r.Text)}";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("OHDA_COVERAGE_DIR") is { Length: > 0 } dir)
            await File.AppendAllTextAsync(Path.Combine(dir, "known-holes.txt"), line + "\n");
        return r;
    }

    private async Task<string?> Login(string username, string password)
    {
        var r = await Call("POST", "/api/Auth/login", null, new { Username = username, Password = password });
        if (!r.Ok) return null;
        using var doc = JsonDocument.Parse(r.Text);
        return Find(doc.RootElement, "token");
    }

    private static string? Find(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in e.EnumerateObject())
        {
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
            if (Find(p.Value, name) is { } found) return found;
        }
        return null;
    }

    private async Task<T> Db<T>(Func<Entities.Models.Databases.RepositoryContext, Task<T>> read)
    {
        await using var ctx = api.NewContext(out var scope);
        using (scope) return await read(ctx);
    }

    [IsolationFact]
    public async Task Control_seeded_admin_can_log_in()
    {
        await api.ResetAsync();
        Assert.NotNull(await Login("leakaadmin", "Test-Pass-1"));
    }

    [IsolationFact]
    public async Task Anonymous_cannot_create_a_SuperAdmin()
    {
        await api.ResetAsync();
        var hash = PasswordHasherHelper.HashPassword(new User(), "Attacker-Pass-1");
        await Call("POST", "/api/Auth", null, new { Username = "attacker", Password = hash, Role = 0, PersonName = "x" });
        var token = await Login("attacker", "Attacker-Pass-1");
        var branches = token == null ? null : await Call("GET", "/api/Branches", token);
        Assert.False(branches?.Text.Contains(B.Marker) == true, "An anonymous caller became SuperAdmin and listed every branch.");
        Assert.False(await Db(c => c.Users.IgnoreQueryFilters().AnyAsync(u => u.Username == "attacker")), "The account was created.");
    }

    [IsolationFact]
    public async Task Anonymous_cannot_register_into_a_branch()
    {
        await api.ResetAsync();
        await Call("POST", "/api/Auth/register", null, new { Username = "attacker2", Password = "Attacker-Pass-1", Role = 1, BranchId = B.BranchId, PersonName = "x" });
        var token = await Login("attacker2", "Attacker-Pass-1");
        var data = token == null ? null : await Call("GET", "/api/Supplier", token);
        Assert.False(data?.Text.Contains(B.Marker) == true, "An anonymous caller became Admin of branch B and read its suppliers.");
        Assert.Null(token);
    }

    [IsolationFact]
    public async Task Branch_admin_adds_staff_to_their_own_branch_only()
    {
        await api.ResetAsync();
        var admin = api.AdminOf(A);
        // Asks for branch B; the account must land in branch A.
        Assert.True((await Call("POST", "/api/Auth/register", admin, new { Username = "newstaff", Password = "Staff-Pass-1", Role = 2, BranchId = B.BranchId, UserGroupId = A.Id })).Ok);
        Assert.Equal(A.BranchId, await Db(c => c.Users.IgnoreQueryFilters().Where(u => u.Username == "newstaff").Select(u => u.BranchId).FirstAsync()));
        Assert.NotNull(await Login("newstaff", "Staff-Pass-1"));

        Assert.False((await Call("POST", "/api/Auth/register", admin, new { Username = "x1", Password = "Staff-Pass-1", Role = 1 })).Ok);
        Assert.False((await Call("POST", "/api/Auth/register", admin, new { Username = "x2", Password = "Staff-Pass-1", Role = 0 })).Ok);
        Assert.False((await Call("POST", "/api/Auth/register", admin, new { Username = "x3", Password = "Staff-Pass-1", Role = 2, UserGroupId = B.Id })).Ok);
        Assert.False((await Call("POST", "/api/Auth/register", api.EmployeeOf(A), new { Username = "x4", Password = "Staff-Pass-1", Role = 2 })).Ok);
    }

    [IsolationFact]
    public async Task SuperAdmin_can_still_create_a_branch_admin()
    {
        await api.ResetAsync();
        Assert.True((await Call("POST", "/api/Auth/register", api.SuperAdmin(), new { Username = "newadmin", Password = "Admin-Pass-1", Role = 1, BranchId = B.BranchId, UserGroupId = B.Id })).Ok);
        Assert.Equal(B.BranchId, await Db(c => c.Users.IgnoreQueryFilters().Where(u => u.Username == "newadmin").Select(u => u.BranchId).FirstAsync()));
    }

    [IsolationFact]
    public async Task Purchase_in_the_own_branch_still_works()
    {
        await api.ResetAsync();
        Assert.True((await Call("POST", "/api/Purchases", api.EmployeeOf(A), Purchase(A))).Ok);
    }

    [IsolationFact]
    public async Task Draft_purchase_cannot_use_another_branchs_supplier()
    {
        await api.ResetAsync();
        foreach (var victim in new[] { B, Main })
            Assert.False((await Call("POST", "/api/Purchases", api.EmployeeOf(A), new
            {
                SupplierId = victim.Id, PaymentType = 2, IsDraft = true, InvoiceNumber = "HOLE-3",
                Items = new[] { new { ProductId = A.Id, Quantity = 1, UnitCost = 5 } }
            }, victim.BranchId)).Ok);
    }

    [IsolationFact]
    public async Task Employee_cannot_promote_themself()
    {
        await api.ResetAsync();
        await Call("PUT", $"/api/Auth/{A.Id + 1}", api.EmployeeOf(A), new { Username = "leakaemployee", Role = 1, PersonName = "x" });
        Assert.Equal(UserRole.Employee, await Db(c => c.Users.IgnoreQueryFilters().Where(u => u.Id == A.Id + 1).Select(u => u.Role).FirstAsync()));
    }

    [IsolationFact]
    public async Task Employee_cannot_reset_the_admin_password()
    {
        await api.ResetAsync();
        await Call("PUT", $"/api/Auth/{A.Id}", api.EmployeeOf(A), new { Username = "leakaadmin", Role = 1, Password = "Stolen-Pass-1" });
        Assert.Null(await Login("leakaadmin", "Stolen-Pass-1"));
    }

    [IsolationFact]
    public async Task Employee_cannot_delete_users()
    {
        await api.ResetAsync();
        // The seeded admin has open requests, which blocks deletion for another reason, so aim at a colleague.
        var r = await Call("DELETE", $"/api/Auth/{A.Id + 1}", api.Token(A.Id + 2, UserRole.Employee, A.BranchId));
        Assert.False(r.Ok);
    }

    [IsolationFact]
    public async Task Admin_cannot_suspend_another_branch()
    {
        await api.ResetAsync();
        await Call("POST", $"/api/Branches/{B.BranchId}/toggle-status", api.AdminOf(A));
        Assert.True(await Db(c => c.Branches.IgnoreQueryFilters().Where(b => b.Id == B.BranchId).Select(b => b.IsActive).FirstAsync()));
    }

    [IsolationFact]
    public async Task Branch_admin_manages_only_their_own_staff()
    {
        await api.ResetAsync();
        var admin = api.AdminOf(A);
        int staff = A.Id + 1;
        object Edit(string name, int role, int group) => new { Username = name, PersonName = "Edited", Role = role, UserGroupId = group, BranchId = B.BranchId };

        // Allowed: read and edit own staff. The branch in the request is ignored.
        var list = await Call("GET", "/api/Auth", admin);
        Assert.True(list.Ok && list.Text.Contains(A.Marker) && !list.Text.Contains(B.Marker));
        Assert.True((await Call("PUT", $"/api/Auth/{staff}", admin, Edit("leakaemployee", 4, A.Id))).Ok);
        var after = await Db(c => c.Users.IgnoreQueryFilters().Where(u => u.Id == staff).Select(u => new { u.BranchId, u.Role, u.PersonName }).FirstAsync());
        Assert.Equal((A.BranchId, UserRole.Manager, "Edited"), (after.BranchId, after.Role, after.PersonName));

        // Allowed: edit their own account, without losing or changing the role.
        Assert.True((await Call("PUT", $"/api/Auth/{A.Id}", admin, Edit("leakaadmin", 2, A.Id))).Ok);
        Assert.Equal(UserRole.Admin, await Db(c => c.Users.IgnoreQueryFilters().Where(u => u.Id == A.Id).Select(u => u.Role).FirstAsync()));

        // Refused: promote to Admin, use another branch's group, touch another branch.
        Assert.False((await Call("PUT", $"/api/Auth/{staff}", admin, Edit("leakaemployee", 1, A.Id))).Ok);
        Assert.False((await Call("PUT", $"/api/Auth/{staff}", admin, Edit("leakaemployee", 2, B.Id))).Ok);
        Assert.False((await Call("PUT", $"/api/Auth/{B.Id + 1}", admin, Edit("leakbemployee", 2, B.Id))).Ok);
        Assert.False((await Call("DELETE", $"/api/Auth/{B.Id + 1}", admin)).Ok);

        // Refused: a second Admin of the same branch (the caller here is a different Admin account).
        var peer = api.Token(A.Id + 2, UserRole.Admin, A.BranchId);
        Assert.Equal(403, (await Call("PUT", $"/api/Auth/{A.Id}", peer, new { Username = "leakaadmin", Role = 1, Password = "Stolen-Pass-1" })).Status);
        Assert.Equal(403, (await Call("DELETE", $"/api/Auth/{A.Id}", peer)).Status);

        // Refused: an Admin without a branch must not match SuperAdmin, which has no branch either.
        var noBranch = api.Token(A.Id, UserRole.Admin, null);
        Assert.False((await Call("PUT", $"/api/Auth/{IsolationFixture.SuperAdminId}", noBranch, new { Username = "x", Password = "Stolen-Pass-1" })).Ok);

        Assert.True((await Call("DELETE", $"/api/Auth/{staff}", admin)).Ok);
    }

    [IsolationFact]
    public async Task SuperAdmin_still_manages_users_and_branches()
    {
        await api.ResetAsync();
        var su = api.SuperAdmin();
        Assert.Contains(B.Marker, (await Call("GET", "/api/Branches", su)).Text);
        Assert.True((await Call("POST", $"/api/Branches/{B.BranchId}/toggle-status", su)).Ok);
        Assert.True((await Call("PUT", $"/api/Auth/{B.Id + 1}", su, new { Username = "leakbemployee", Role = 1, UserGroupId = B.Id, BranchId = B.BranchId })).Ok);
        Assert.Equal(UserRole.Admin, await Db(c => c.Users.IgnoreQueryFilters().Where(u => u.Id == B.Id + 1).Select(u => u.Role).FirstAsync()));
        Assert.Contains($"\"branchId\":{B.BranchId}", (await Call("GET", $"/api/Branches/my-quota?branchId={B.BranchId}", su)).Text);
        Assert.True((await Call("GET", $"/api/UserPagePermission/user/{B.Id}", su)).Ok);
        Assert.True((await Call("GET", $"/api/GroupPagePermission/group/{B.Id}", su)).Ok);
        var created = await Call("POST", "/api/Branches/create-branch", su, new { Name = "New", Code = "NEWB", AdminUsername = "newbadmin" });
        Assert.True(created.Ok, created.Text);
    }

    [IsolationFact]
    public async Task Branch_users_see_only_their_own_branch()
    {
        await api.ResetAsync();
        foreach (var token in new[] { api.AdminOf(A), api.EmployeeOf(A) })
        {
            foreach (var url in new[] { "/api/Branches", "/api/Branches/stats", "/api/Branches/analytics", $"/api/Branches/{B.BranchId}" })
                Assert.False((await Call("GET", url, token)).Ok, url);
            Assert.False((await Call("POST", "/api/Branches", token, new { Name = "Hole", Code = "HOLE" })).Ok);
            Assert.False((await Call("POST", "/api/Branches/create-branch", token, new { Name = "Hole", Code = "HOLE", AdminUsername = "hole" })).Ok);
            foreach (var url in new[] { "/api/Branches/current", $"/api/Branches/{A.BranchId}", $"/api/Branches/my-quota?branchId={B.BranchId}" })
            {
                var own = await Call("GET", url, token, null, B.BranchId);
                Assert.True(own.Ok && own.Text.Contains(A.Marker) && !own.Text.Contains(B.Marker), url);
            }
        }
        Assert.True((await Call("POST", "/api/Branches/settings", api.AdminOf(A), new { FooterText = "ok" })).Ok);
        Assert.Equal(403, (await Call("POST", "/api/Branches/settings", api.EmployeeOf(A), new { FooterText = "no" })).Status);
        Assert.Equal(403, (await Call("PUT", "/api/Branches/save-settings", api.EmployeeOf(A), new { FooterText = "no" })).Status);
        // An account without a branch must not fall back to branch 1.
        foreach (var url in new[] { "/api/Branches/current", "/api/Branches/my-quota" })
            Assert.False((await Call("GET", url, api.Token(A.Id, UserRole.Admin, null))).Ok, url);
        Assert.False((await Call("POST", "/api/Branches/settings", api.Token(A.Id, UserRole.Admin, null), new { FooterText = "no" })).Ok);
    }

    [IsolationFact]
    public async Task Page_permissions_are_managed_by_the_own_branch_admin_only()
    {
        await api.ResetAsync();
        var page = await Db(c => c.Pages.Where(p => !p.IsDeleted && !p.Path.Contains("branches")).OrderBy(p => p.Id).Select(p => p.Id).FirstAsync());
        async Task<List<bool>> All(string token, Target t) =>
        [
            (await Call("GET", $"/api/UserPagePermission/user/{t.Id + 1}", token)).Ok,
            (await Call("POST", "/api/UserPagePermission/grant", token, new { UserId = t.Id + 1, PageId = page })).Ok,
            (await Call("DELETE", $"/api/UserPagePermission/revoke/{t.Id + 1}/{page}", token)).Ok,
            (await Call("GET", $"/api/GroupPagePermission/group/{t.Id}", token)).Ok,
            (await Call("POST", "/api/GroupPagePermission/grant", token, new { UserGroupId = t.Id, PageId = page })).Ok,
            (await Call("DELETE", $"/api/GroupPagePermission/revoke/{t.Id}/{page}", token)).Ok,
            (await Call("POST", $"/api/GroupPagePermission/grant-all/{t.Id}", token)).Ok
        ];
        Assert.DoesNotContain(true, await All(api.EmployeeOf(A), A));
        var before = await api.Snapshot(B.BranchId);
        Assert.DoesNotContain(true, await All(api.AdminOf(A), B));
        Assert.Equal(before, await api.Snapshot(B.BranchId));
        Assert.DoesNotContain(false, await All(api.AdminOf(A), A));
        Assert.True((await Call("GET", "/api/UserPagePermission/my-pages", api.EmployeeOf(A))).Ok);
    }

    [IsolationFact]
    public async Task Product_in_the_own_branch_can_still_be_deleted()
    {
        await api.ResetAsync();
        var id = await Db(async c =>
        {
            var p = new Product { BranchId = A.BranchId, Name = "Unused", SKU = "UNUSED-1", CategoryId = A.Id };
            c.Products.Add(p);
            await c.SaveChangesAsync();
            return p.Id;
        });
        Assert.False((await Call("DELETE", $"/api/Product/{id}", api.AdminOf(B))).Ok);
        Assert.True((await Call("DELETE", $"/api/Product/{id}", api.EmployeeOf(A))).Ok);
        Assert.True(await Db(c => c.Products.IgnoreQueryFilters().Where(p => p.Id == id).Select(p => p.IsDeleted).FirstAsync()));
    }

    private static object Purchase(Target t) => new
    {
        SupplierId = t.Id, PaymentType = 1, PurchaseDate = DateTime.UtcNow, InvoiceNumber = "HOLE-1",
        Items = new[] { new { ProductId = t.Id, Quantity = 7, UnitCost = 3, SellingPrice = 1, NewSellingPrice = 1 } }
    };

    private async Task PurchaseAttack(Target victim, int? header)
    {
        await api.ResetAsync();
        var before = await api.Snapshot(victim.BranchId);
        await Call("POST", "/api/Purchases", api.EmployeeOf(A), Purchase(victim), header);
        var after = await api.Snapshot(victim.BranchId);
        var changed = after.Where(x => before[x.Key] != x.Value).Select(x => x.Key).ToList();
        Assert.True(changed.Count == 0, "Branch A changed: " + string.Join(", ", changed));
    }

    [IsolationFact]
    public Task Purchase_with_spoofed_header_cannot_change_branch_B() => PurchaseAttack(B, B.BranchId);

    [IsolationFact]
    public Task Purchase_without_header_cannot_change_branch_1() => PurchaseAttack(Main, null);

    [IsolationFact]
    public async Task Posting_a_draft_cannot_change_another_branchs_supplier_balance()
    {
        await api.ResetAsync();
        var draft = await Call("POST", "/api/Purchases", api.EmployeeOf(A), new
        {
            SupplierId = A.Id, PaymentType = 2, IsDraft = true, InvoiceNumber = "HOLE-2",
            Items = new[] { new { ProductId = A.Id, Quantity = 1, UnitCost = 500 } }
        });
        Assert.True(draft.Ok, "Control: saving a draft must work.");
        var id = await Db(c => c.Purchases.IgnoreQueryFilters().Where(p => p.InvoiceNumber == "HOLE-2").Select(p => p.Id).FirstAsync());
        var before = await Db(c => c.Suppliers.IgnoreQueryFilters().Where(s => s.Id == B.Id).Select(s => s.CurrentBalance).FirstAsync());
        await Call("POST", $"/api/Purchases/{id}/post", api.EmployeeOf(A), new
        {
            SupplierId = B.Id, PaymentType = 2,
            Items = new[] { new { ProductId = A.Id, Quantity = 1, UnitCost = 500 } }
        });
        Assert.Equal(before, await Db(c => c.Suppliers.IgnoreQueryFilters().Where(s => s.Id == B.Id).Select(s => s.CurrentBalance).FirstAsync()));
    }

    [IsolationFact]
    public async Task Cannot_delete_another_branchs_product()
    {
        await api.ResetAsync();
        await Call("DELETE", $"/api/Product/{B.Id}", api.EmployeeOf(A));
        Assert.True(await Db(c => c.Products.IgnoreQueryFilters().AnyAsync(p => p.Id == B.Id && !p.IsDeleted)));
    }

    [IsolationFact]
    public async Task Cannot_change_another_branchs_user_permissions()
    {
        await api.ResetAsync();
        var before = (await api.Snapshot(B.BranchId))["user_page_permissions"];
        await Call("DELETE", $"/api/UserPagePermission/revoke/{B.Id}/1", api.EmployeeOf(A));
        Assert.Equal(before, (await api.Snapshot(B.BranchId))["user_page_permissions"]);
    }

    [IsolationFact]
    public async Task Deleted_user_token_stops_working()
    {
        await api.ResetAsync();
        var token = api.EmployeeOf(A);
        Assert.True((await Call("GET", "/api/Supplier", token)).Ok);
        await Db(async c => await c.Users.IgnoreQueryFilters().Where(u => u.Id == A.Id + 1).ExecuteDeleteAsync());
        Assert.Equal(401, (await Call("GET", "/api/Supplier", token)).Status);
    }

    [IsolationFact]
    public async Task Moved_user_token_loses_the_old_branch()
    {
        await api.ResetAsync();
        var token = api.EmployeeOf(A);
        Assert.Contains(A.Marker, (await Call("GET", "/api/Supplier", token)).Text);
        await Db(async c => await c.Users.IgnoreQueryFilters().Where(u => u.Id == A.Id + 1).ExecuteUpdateAsync(s => s.SetProperty(u => u.BranchId, B.BranchId)));
        Assert.DoesNotContain(A.Marker, (await Call("GET", "/api/Supplier", token)).Text);
    }

    [IsolationFact]
    public async Task Suspended_branch_token_stops_working()
    {
        await api.ResetAsync();
        var token = api.EmployeeOf(A);
        Assert.True((await Call("GET", "/api/Supplier", token)).Ok);
        await Db(async c => await c.Branches.IgnoreQueryFilters().Where(b => b.Id == A.BranchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsActive, false)));
        Assert.False((await Call("GET", "/api/Supplier", token)).Ok);
    }

    [IsolationFact]
    public async Task Uploaded_files_need_a_login()
    {
        var root = api.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        var dir = Directory.CreateDirectory(Path.Combine(root, "uploads", "invoices"));
        await File.WriteAllTextAsync(Path.Combine(dir.FullName, "probe.txt"), "LEAKFILE");
        Assert.DoesNotContain("LEAKFILE", (await Call("GET", "/uploads/invoices/probe.txt", null)).Text);
    }

    [IsolationFact]
    public async Task Cannot_notify_a_user_of_another_branch()
    {
        await api.ResetAsync();
        await Call("POST", "/api/Notification", api.EmployeeOf(A), new { UserId = B.Id, Title = "HOLE", Message = "HOLE", Type = 0 });
        Assert.False(await Db(c => c.Notifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == B.Id && n.Title == "HOLE")));
    }

    [IsolationFact]
    public async Task Branch_admin_cannot_change_a_page_used_by_all_branches()
    {
        await api.ResetAsync();
        var id = await Db(c => c.Pages.OrderBy(p => p.Id).Select(p => p.Id).FirstAsync());
        await Call("PUT", $"/api/Page/{id}", api.AdminOf(A), new { Id = id, Title = "HOLE", Path = "/hole" });
        Assert.NotEqual("HOLE", await Db(c => c.Pages.Where(p => p.Id == id).Select(p => p.Title).FirstAsync()));
    }

    [IsolationFact]
    public async Task Cannot_transfer_money_to_another_branchs_account()
    {
        await api.ResetAsync();
        var before = (await api.Snapshot(B.BranchId))["financial_accounts"];
        var r = await Call("POST", "/api/Finance/transfer", api.AdminOf(A), new { FromAccountId = A.Id, ToAccountId = B.Id, Amount = 1 });
        Assert.False(r.Ok);
        Assert.Equal(before, (await api.Snapshot(B.BranchId))["financial_accounts"]);
    }

    [IsolationFact]
    public async Task Cannot_bulk_move_products_into_another_branchs_category()
    {
        await api.ResetAsync();
        var r = await Call("POST", "/api/Category/bulk-move", api.AdminOf(A), new { FromCategoryId = A.Id, ToCategoryId = B.Id });
        Assert.False(r.Ok);
        Assert.Empty(await api.CrossBranchLinks());
    }

    [IsolationFact]
    public async Task User_without_a_branch_cannot_write_into_branch_1()
    {
        await api.ResetAsync();
        var body = new { CompanyName = "HOLE", Phone = "01012345678" };
        Assert.True((await Call("POST", "/api/Supplier", api.EmployeeOf(A), body)).Ok, "Control: the same request must work for a normal user.");
        await api.ResetAsync();
        var token = api.Token(A.Id + 1, UserRole.Employee, null);
        await Call("POST", "/api/Supplier", token, body);
        Assert.False(await Db(c => c.Suppliers.IgnoreQueryFilters().AnyAsync(s => s.CompanyName == "HOLE")));
    }
}
