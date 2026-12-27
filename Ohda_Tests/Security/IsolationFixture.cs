using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Entities.Models.Databases;
using Entities.Models.Databases.PostgresDb;
using Entities.Models.Enums;
using Entities.Models.Interfaces;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Service_API.Helpers;

namespace Ohda_Tests.Security;

/// <summary>
/// Runs only when OHDA_TEST_POSTGRES points at a disposable PostgreSQL server, for example
/// "Host=127.0.0.1;Port=55439;Username=ohdatest". The configured application database is never used.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class IsolationFactAttribute : FactAttribute
{
    public IsolationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OHDA_TEST_POSTGRES")))
            Skip = "Set OHDA_TEST_POSTGRES to a disposable PostgreSQL server to run the isolation tests.";
    }
}

public sealed record Target(string Marker, int Id, int BranchId);
public sealed record Reply(int Status, string Text, bool Ok);

public sealed class IsolationFixture : IAsyncLifetime
{
    // Every seeded row of a branch has the same primary key, so an {id} in any route is that branch's row.
    public static readonly Target A = new("LEAKA", 100100, 100100);
    public static readonly Target B = new("LEAKB", 200200, 200200);
    // Branch 1 is special: several fallbacks in the code default to it.
    public static readonly Target Main = new("LEAKM", 300300, 1);

    public const int SuperAdminId = 900900;
    private const string TestKey = "isolation-test-signing-key-not-used-anywhere-else-0123456789";

    private readonly string _server = (Environment.GetEnvironmentVariable("OHDA_TEST_POSTGRES") ?? "").TrimEnd(';');
    private readonly string _db = "ohda_isolation_test_" + Guid.NewGuid().ToString("N")[..8];
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), "ohda-isolation-" + Guid.NewGuid().ToString("N")[..8]);
    private WebApplicationFactory<Service_API.Program> _factory = null!;

    public HttpClient Client { get; private set; } = null!;
    public IServiceProvider Services => _factory.Services;
    public string ConnectionString => $"{_server};Database={_db}";
    public List<string> SeedErrors { get; } = [];

    public async Task InitializeAsync()
    {
        if (_server.Length == 0) return;
        // Npgsql reads this switch once, on first use, so it must come before any connection.
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        await Admin($"CREATE DATABASE {_db}");
        Directory.CreateDirectory(_webRoot);

        // Environment variables are read before Program touches any connection, so appsettings cannot win.
        Environment.SetEnvironmentVariable("DatabaseProvider", "Postgres");
        Environment.SetEnvironmentVariable("ConnectionStrings__PostgresConnection", ConnectionString);
        Environment.SetEnvironmentVariable("ConnectionStrings__SqlServerConnection", "Server=127.0.0.1,1;Database=none;Connect Timeout=1");
        Environment.SetEnvironmentVariable("JwtSettings__SecretKey", TestKey);
        Environment.SetEnvironmentVariable("SeedDemoData", "0");

        // The app's migrations do not run on an empty PostgreSQL database, so build the schema from the EF model.
        var options = new DbContextOptionsBuilder<PostgresContext>().UseNpgsql(ConnectionString).UseSnakeCaseNamingConvention().Options;
        await using (var schema = new PostgresContext(options, new ConfigurationBuilder().Build()))
            await schema.Database.EnsureCreatedAsync();

        _factory = new WebApplicationFactory<Service_API.Program>()
            .WithWebHostBuilder(b => b.UseEnvironment("IsolationTest").UseWebRoot(_webRoot).ConfigureTestServices(services =>
            {
                // Timed jobs would change rows between snapshots.
                foreach (var job in services.Where(x => x.ImplementationType == typeof(Service_API.Services.ExpiryBackgroundWorker)
                             || x.ImplementationType == typeof(Service_API.Services.BookingReminderBackgroundWorker)).ToList())
                    services.Remove(job);
            }));
        var console = Console.Out;
        var startup = new StringWriter();
        Console.SetOut(startup);
        try { Client = _factory.CreateClient(new() { AllowAutoRedirect = false }); }
        finally { Console.SetOut(console); }
        if (Environment.GetEnvironmentVariable("OHDA_COVERAGE_DIR") is { Length: > 0 } dir)
            await File.WriteAllTextAsync(Path.Combine(dir, $"startup-{_db}.txt"), startup.ToString());

        await using (var ctx = NewContext(out var scope))
        using (scope)
        {
            var actual = new NpgsqlConnectionStringBuilder(ctx.Database.GetConnectionString()).Database;
            if (actual != _db) throw new InvalidOperationException($"Refusing to run: the API is using '{actual}'.");
        }

        await SeedAsync();
        BuildSql();
        await Execute("create schema iso_snap; " + string.Join(" ", _all!.Select(t => $"create table iso_snap.\"{t}\" as select * from public.\"{t}\";")));
        _clean = await Fingerprint();
    }

    public async Task DisposeAsync()
    {
        if (_server.Length == 0) return;
        await _factory.DisposeAsync();
        await Admin($"DROP DATABASE IF EXISTS {_db} WITH (FORCE)");
        if (Directory.Exists(_webRoot)) Directory.Delete(_webRoot, true);
    }

    private async Task Admin(string sql)
    {
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection($"{_server};Database=postgres;Pooling=false");
        await c.OpenAsync();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // The API's log sink keeps a session open.
                await using var kick = new NpgsqlCommand($"select pg_terminate_backend(pid) from pg_stat_activity where datname like '{_db}%'", c);
                await kick.ExecuteNonQueryAsync();
                await using var cmd = new NpgsqlCommand(sql, c);
                await cmd.ExecuteNonQueryAsync();
                return;
            }
            catch (PostgresException ex) when (ex.SqlState == "55006" && attempt < 20)
            {
                await Task.Delay(150);
            }
        }
    }

    private Dictionary<string, string> _clean = [];

    /// <summary>Puts every changed table back to its freshly seeded state and drops cached responses.</summary>
    public async Task ResetAsync()
    {
        (Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>() as Microsoft.Extensions.Caching.Memory.MemoryCache)?.Clear();
        var dirty = (await Fingerprint()).Where(x => _clean[x.Key] != x.Value).Select(x => x.Key).ToList();
        if (dirty.Count == 0) return;
        // Replica mode switches foreign-key triggers off, so tables can be restored in any order.
        await Execute("begin; set local session_replication_role = replica; " + string.Join(" ", dirty.Select(t =>
            $"delete from public.\"{t}\"; insert into public.\"{t}\" overriding system value select * from iso_snap.\"{t}\";")) + " commit;");
        if ((await Fingerprint()).Any(x => _clean[x.Key] != x.Value)) throw new InvalidOperationException("The test database could not be restored.");
    }

    public Task ClearCacheAsync()
    {
        (Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>() as Microsoft.Extensions.Caching.Memory.MemoryCache)?.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Removes every row owned by these branches. Users and the branches themselves stay, so logins still work.</summary>
    public async Task RemoveRowsAsync(params int[] branches) =>
        await Execute("begin; set local session_replication_role = replica; " + string.Join(" ",
            from t in _tables! where t.Table is not ("users" or "branches") from b in branches
            select $"delete from public.\"{t.Table}\" where {string.Format(t.Filter, b)};") + " commit;");

    private async Task Execute(string sql)
    {
        await using var c = new NpgsqlConnection(ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>A context with no HTTP request that acts as SuperAdmin, for seeding and checking only.</summary>
    public RepositoryContext NewContext(out IServiceScope scope)
    {
        scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ICurrentTenant>().SetTenant(null, null, true);
        return scope.ServiceProvider.GetRequiredService<RepositoryContext>();
    }

    public string Token(long id, UserRole role, int? branchId)
    {
        using var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>()
            .GenerateToken(new User { Id = id, Username = "test-" + id, Role = role, BranchId = branchId }).Token;
    }

    public string AdminOf(Target t) => Token(t.Id, UserRole.Admin, t.BranchId);
    public string EmployeeOf(Target t) => Token(t.Id + 1, UserRole.Employee, t.BranchId);
    public string SuperAdmin() => Token(SuperAdminId, UserRole.SuperAdmin, null);

    public async Task<Reply> Send(string method, string url, string? token, HttpContent? body = null, int? headerBranch = null)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), url) { Content = body };
        if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (headerBranch != null) req.Headers.Add("X-Branch-Id", headerBranch.ToString());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            using var res = await Client.SendAsync(req, cts.Token);
            var bytes = await res.Content.ReadAsByteArrayAsync(cts.Token);
            var text = ReadText(bytes);
            var ok = res.IsSuccessStatusCode && !text.Contains("\"isDone\":false", StringComparison.OrdinalIgnoreCase);
            return new Reply((int)res.StatusCode, text, ok);
        }
        catch (Exception ex)
        {
            return new Reply(0, ex.GetType().Name + ": " + ex.Message, false);
        }
    }

    public static StringContent Json(object value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static string ReadText(byte[] bytes)
    {
        // xlsx is a zip: read the cells, not the compressed bytes
        if (bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K')
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            var sb = new StringBuilder();
            foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".xml")))
                using (var r = new StreamReader(e.Open())) sb.Append(r.ReadToEnd());
            return sb.ToString();
        }
        return Encoding.UTF8.GetString(bytes);
    }

    public IReadOnlyList<ApiDescription> Endpoints() =>
        Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items
            .SelectMany(g => g.Items).OrderBy(d => d.RelativePath).ThenBy(d => d.HttpMethod).ToList();

    // ---------- state checks ----------

    private List<(string Table, string Filter)>? _tables;
    private List<string>? _all;
    private List<string>? _crossFk;

    private void BuildSql()
    {
        using var ctx = NewContext(out var scope);
        using (scope)
        {
            _tables = [];
            _crossFk = [];
            _all = ctx.Model.GetEntityTypes().Select(e => e.GetTableName()).OfType<string>().Distinct().ToList();
            foreach (var e in ctx.Model.GetEntityTypes().Where(e => e.GetTableName() != null))
            {
                var table = e.GetTableName()!;
                var store = StoreObjectIdentifier.Table(table, e.GetSchema());
                if (e.ClrType == typeof(Branch)) _tables.Add((table, "id = {0}"));
                else if (e.FindProperty("BranchId") is { } bp) _tables.Add((table, $"\"{bp.GetColumnName(store)}\" = {{0}}"));

                if (!typeof(ITenantEntity).IsAssignableFrom(e.ClrType) && e.ClrType != typeof(User)) continue;
                foreach (var fk in e.GetForeignKeys())
                {
                    var p = fk.PrincipalEntityType;
                    if (!typeof(ITenantEntity).IsAssignableFrom(p.ClrType) && p.ClrType != typeof(User)) continue;
                    var pStore = StoreObjectIdentifier.Table(p.GetTableName()!, p.GetSchema());
                    var col = fk.Properties[0].GetColumnName(store);
                    var pcol = fk.PrincipalKey.Properties[0].GetColumnName(pStore);
                    var bcol = e.FindProperty("BranchId")!.GetColumnName(store);
                    var pbcol = p.FindProperty("BranchId")!.GetColumnName(pStore);
                    _crossFk.Add($"select '{table}.{col} -> {p.GetTableName()}' k, count(*) c from \"{table}\" d join \"{p.GetTableName()}\" p on d.\"{col}\" = p.\"{pcol}\" where d.\"{bcol}\" <> p.\"{pbcol}\"");
                }
            }
        }
    }

    /// <summary>One hash per table over every row that belongs to the branch.</summary>
    public async Task<Dictionary<string, string>> Snapshot(int branchId)
    {
        if (_tables == null) BuildSql();
        var sql = string.Join(" union all ", _tables!.Select(t =>
            $"select '{t.Table}', count(*) || ':' || coalesce(md5(string_agg(t::text, '|' order by t::text)), '') from \"{t.Table}\" t where {string.Format(t.Filter, branchId)}"));
        return await Query(sql);
    }

    private async Task<Dictionary<string, string>> Fingerprint() =>
        await Query(string.Join(" union all ", _all!.Select(t =>
            $"select '{t}', count(*) || ':' || coalesce(md5(string_agg(t::text, '|' order by t::text)), '') from public.\"{t}\" t")));

    /// <summary>Rows of one branch that point at rows of another branch, counted per foreign key.</summary>
    public async Task<Dictionary<string, string>> CrossBranchLinks()
    {
        if (_crossFk == null) BuildSql();
        return await Query($"select k, c::text from ({string.Join(" union all ", _crossFk!)}) x where c > 0");
    }

    private async Task<Dictionary<string, string>> Query(string sql)
    {
        await using var c = new NpgsqlConnection(ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await using var r = await cmd.ExecuteReaderAsync();
        var d = new Dictionary<string, string>();
        while (await r.ReadAsync()) d[r.GetString(0)] = r.GetString(1);
        return d;
    }

    // ---------- seeding ----------

    private readonly HashSet<(Type, int)> _seeded = [];

    private async Task SeedAsync()
    {
        foreach (var t in new[] { Main, A, B })
        {
            using var ctx = NewContext(out var scope);
            using (scope)
            {
                var branch = await ctx.Branches.FirstOrDefaultAsync(b => b.Id == t.BranchId);
                if (branch == null) ctx.Branches.Add(branch = new Branch { Id = t.BranchId });
                branch.Name = t.Marker + "_Branch";
                branch.Code = t.Marker;
                branch.IsActive = true;
                branch.MaxUsers = 1000;
                branch.MaxProducts = 100000;
                branch.TimeZone = "Africa/Cairo";
                branch.Currency = "EGP";
                await ctx.SaveChangesAsync();
                var group = new UserGroup { Id = t.Id, BranchId = t.BranchId, Name = t.Marker + "_Group" };
                ctx.UserGroups.Add(group);
                await ctx.SaveChangesAsync();
                foreach (var (offset, role) in new[] { (0, UserRole.Admin), (1, UserRole.Employee) })
                {
                    var u = new User
                    {
                        Id = t.Id + offset, Username = $"{t.Marker.ToLower()}{role}".ToLower(), PersonName = t.Marker + "_" + role, Role = role,
                        BranchId = t.BranchId, UserGroupId = t.Id, Email = $"{t.Marker}{offset}@test.local", PhoneNumber = "01000000000"
                    };
                    u.PasswordHash = PasswordHasherHelper.HashPassword(u, "Test-Pass-1");
                    ctx.Users.Add(u);
                }
                await ctx.SaveChangesAsync();
            }
        }

        using (var ctx = NewContext(out var scope))
        using (scope)
        {
            ctx.Users.Add(new User { Id = SuperAdminId, Username = "isolation-super", Role = UserRole.SuperAdmin, PasswordHash = "x" });
            await ctx.SaveChangesAsync();
        }

        foreach (var t in new[] { Main, A, B })
        {
            _seeded.Add((typeof(User), t.Id));
            _seeded.Add((typeof(UserGroup), t.Id));
        }

        List<IEntityType> order;
        using (var ctx = NewContext(out var scope))
        using (scope) order = Sort(ctx.Model.GetEntityTypes().Where(e =>
            typeof(ITenantEntity).IsAssignableFrom(e.ClrType) || e.ClrType == typeof(PlatformAuditLog)).ToList());

        foreach (var type in order.Where(e => e.ClrType != typeof(UserGroup)))
            foreach (var t in new[] { Main, A, B })
            {
                using var ctx = NewContext(out var scope);
                using (scope)
                {
                    try
                    {
                        ctx.Add(await Make(ctx, type.ClrType, t));
                        await ctx.SaveChangesAsync();
                        _seeded.Add((type.ClrType, t.Id));
                    }
                    catch (Exception ex)
                    {
                        SeedErrors.Add($"{type.ClrType.Name}/{t.Marker}: {ex.GetBaseException().Message}");
                    }
                }
            }
    }

    private static List<IEntityType> Sort(List<IEntityType> all)
    {
        var done = new List<IEntityType>();
        bool Needs(IEntityType from, IEntityType to, HashSet<IEntityType> seen) => seen.Add(from) &&
            from.GetForeignKeys().Any(f => f.IsRequired && (f.PrincipalEntityType == to || Needs(f.PrincipalEntityType, to, seen)));
        void Visit(IEntityType e, HashSet<IEntityType> path)
        {
            if (done.Contains(e) || !path.Add(e)) return;
            foreach (var fk in e.GetForeignKeys().Where(f => f.PrincipalEntityType != e).OrderByDescending(f => f.IsRequired))
                if (all.Contains(fk.PrincipalEntityType) && (fk.IsRequired || !Needs(fk.PrincipalEntityType, e, []))) Visit(fk.PrincipalEntityType, path);
            if (!done.Contains(e)) done.Add(e);
        }
        foreach (var e in all) Visit(e, []);
        return done;
    }

    private async Task<object> Make(RepositoryContext ctx, Type clr, Target t)
    {
        var meta = ctx.Model.FindEntityType(clr)!;
        var o = Activator.CreateInstance(clr)!;
        var now = DateTime.UtcNow;
        var today = DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Egypt Standard Time").Date, DateTimeKind.Unspecified);
        foreach (var p in meta.GetProperties())
        {
            var pi = p.PropertyInfo;
            if (pi == null || !pi.CanWrite) continue;
            var ty = Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType;
            object? v = null;
            var fk = p.GetContainingForeignKeys().FirstOrDefault();
            if (p.IsPrimaryKey()) v = Convert.ChangeType(t.Id, ty);
            else if (p.Name == "BranchId") v = t.BranchId;
            else if (fk != null)
            {
                var target = fk.PrincipalEntityType.ClrType;
                if (target == typeof(Page)) v = await ctx.Pages.OrderBy(x => x.Id).Select(x => x.Id).FirstAsync();
                else if (target == clr) v = null;
                else if (_seeded.Contains((target, t.Id))) v = Convert.ChangeType(t.Id, ty);
            }
            else if (p.Name is "IsDeleted" or "IsLocked" or "IsClosed" or "IsDraft" or "TrackSerialNumbers" or "HasExpiryDate" or "IsHistorical" or "IsRead") v = false;
            else if (p.Name.StartsWith("Delete")) continue;
            else if (ty == typeof(string))
            {
                if (p.Name.Contains("Json") && p.Name != "PayloadJson") continue;
                var s = p.Name.Contains("Phone") ? "01012345678" : p.Name.StartsWith("Payload") ? $"\"{t.Marker}\""
                    : clr == typeof(OutboxEvent) && p.Name == "Status" ? "Pending" : $"{t.Marker}_{clr.Name}_{p.Name}";
                var max = p.GetMaxLength() ?? 200;
                v = s.Length > max ? s[..max] : s;
                if (clr == typeof(LookupType) && p.Name == "Code") v = s.ToLower(); // the API looks codes up in lower case
            }
            else if (ty.IsEnum) v = clr == typeof(DailyClosing) || clr == typeof(Period) ? Enum.Parse(ty, "Open") : Enum.GetValues(ty).GetValue(0);
            else if (ty == typeof(bool)) v = true;
            else if (ty == typeof(decimal)) v = 100m;
            else if (ty == typeof(double)) v = 5d;
            else if (ty == typeof(TimeSpan)) v = p.Name.Contains("End") ? TimeSpan.FromHours(11) : TimeSpan.FromHours(9);
            else if (ty == typeof(DateTime)) v = p.Name switch
            {
                "ExpiryDate" or "ValidUntil" => now.AddDays(60),
                "EndDate" => today.AddDays(20),
                "StartDate" => today.AddDays(-5),
                "ClosingDate" or "BookingDate" or "HolidayDay" => today,
                "ReminderSentAt" or "ClosedAt" or "EndTime" => null,
                _ => now
            };
            else if (ty == typeof(DateOnly)) v = DateOnly.FromDateTime(today);
            else if (ty == typeof(int)) v = p.Name == "Year" ? today.Year : p.Name == "Month" ? today.Month : 5;
            else if (ty == typeof(long)) v = (long)t.Id;
            if (v != null) pi.SetValue(o, v);
        }
        return o;
    }
}
