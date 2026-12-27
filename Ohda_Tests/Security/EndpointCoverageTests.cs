using System.Text;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Xunit.Abstractions;

namespace Ohda_Tests.Security;

/// <summary>
/// Calls every endpoint the API exposes. New endpoints are picked up automatically.
/// PASS needs a working control: the same request must succeed for the branch that owns the data.
/// </summary>
public class EndpointCoverageTests(IsolationFixture api, ITestOutputHelper output) : IClassFixture<IsolationFixture>
{
    private static readonly HashSet<string> AnonymousAllowed =
    [
        "POST /api/Auth/login", "GET /api/ReportsPdf/public/jobcard/{token}", "GET /api/Department/template"
    ];

    private static readonly string[] SuperAdminOnly = ["Auth", "Branches", "UserPagePermission", "GroupPagePermission", "UserGroup"];

    [IsolationFact]
    public void Seed_covers_every_branch_owned_table() =>
        Assert.True(api.SeedErrors.Count == 0, string.Join("\n", api.SeedErrors));

    [IsolationFact]
    public async Task Every_endpoint_rejects_anonymous_callers()
    {
        var bad = new List<string>();
        foreach (var d in api.Endpoints().Where(d => !AnonymousAllowed.Contains(EndpointProbe.Key(d))))
        {
            var r = await api.Send(d.HttpMethod!, EndpointProbe.Url(d, IsolationFixture.B), null, EndpointProbe.Body(d, IsolationFixture.B));
            if (r.Status != 401) bad.Add($"{EndpointProbe.Key(d)} -> {r.Status}");
        }
        await api.ResetAsync();
        Save("endpoints.tsv", api.Endpoints().Select(d =>
        {
            var meta = d.ActionDescriptor.EndpointMetadata;
            var auth = meta.OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().ToList();
            var roles = auth.Where(x => x.Roles != null).Select(x => x.Roles).Distinct();
            var access = meta.OfType<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().Any() || auth.Count == 0 ? "ANONYMOUS"
                : roles.Any() ? string.Join(" AND ", roles) : "any logged-in user";
            return $"{EndpointProbe.Key(d)}\t{EndpointProbe.Action(d)}\t{access}";
        }));
        Save("anonymous.txt", bad);
        Assert.True(bad.Count == 0, "Reachable without login:\n" + string.Join("\n", bad));
    }

    [IsolationFact]
    public async Task Only_SuperAdmin_and_the_own_branch_admin_reach_management()
    {
        var bad = new List<string>();
        foreach (var d in api.Endpoints().Where(d => SuperAdminOnly.Any(c => EndpointProbe.Action(d).StartsWith(c + "Controller"))
                     && !EndpointProbe.Key(d).Contains("Auth/login")))
            foreach (var (who, token) in new[] { ("Employee", api.EmployeeOf(IsolationFixture.A)), ("Admin", api.AdminOf(IsolationFixture.A)) })
            {
                var r = await api.Send(d.HttpMethod!, EndpointProbe.Url(d, IsolationFixture.B), token, EndpointProbe.Body(d, IsolationFixture.B));
                bad.Add($"{EndpointProbe.Key(d)}\t{who}\t{r.Status}\t{(r.Ok ? "SUCCEEDED" : "refused")}");
                if (d.HttpMethod != "GET") await api.ResetAsync();
            }
        Save("superadmin-only.txt", bad);
        var own = new[] { "/api/Auth/me", "/api/Auth/bootstrap", "/api/Auth/change-password", "/api/Branches/current", "/api/Branches/my-quota", "my-pages" };
        // Decided with the owner: a branch Admin manages accounts, groups and settings of their own branch. These are
        // the lists and forms that name no target; everything above was aimed at branch B and must be refused.
        var adminOwn = new[]
        {
            "GET /api/Auth\t", "GET /api/UserGroup\t", "POST /api/UserGroup\t", "GET /api/UserPagePermission\t",
            "GET /api/GroupPagePermission\t", "POST /api/Branches/settings\t", "PUT /api/Branches/save-settings\t"
        };
        var open = bad.Where(x => x.EndsWith("SUCCEEDED") && !own.Any(x.Contains)
            && !(x.Contains("\tAdmin\t") && adminOwn.Any(x.StartsWith))).ToList();
        Assert.True(open.Count == 0, "Reachable by a normal branch user:\n" + string.Join("\n", open));
    }

    [IsolationFact]
    public async Task Branch_A_reads_never_return_another_branchs_data() => await Sweep(d => d.HttpMethod == "GET", "coverage-read.tsv");

    [IsolationFact]
    public async Task Branch_A_writes_never_touch_another_branchs_data() => await Sweep(d => d.HttpMethod != "GET", "coverage-write.tsv");

    /// <summary>
    /// Totals, counts and PDFs carry no text marker. Remove every other branch's rows: branch A's answer must stay the same.
    /// Then remove branch A's rows: the answer must change, otherwise the endpoint proved nothing.
    /// </summary>
    [IsolationFact]
    public async Task Branch_A_reads_do_not_depend_on_other_branches()
    {
        var gets = Shard(api.Endpoints().Where(d => d.HttpMethod == "GET")).ToList();
        async Task<List<Reply>> Read()
        {
            await api.ClearCacheAsync();
            var all = new List<Reply>();
            foreach (var d in gets) all.Add(await api.Send("GET", EndpointProbe.Url(d, IsolationFixture.A), api.AdminOf(IsolationFixture.A)));
            return all;
        }

        await api.ResetAsync();
        var first = await Read();
        var again = await Read();
        await api.RemoveRowsAsync(IsolationFixture.B.BranchId, IsolationFixture.Main.BranchId);
        var alone = await Read();
        await api.ResetAsync();
        await api.RemoveRowsAsync(IsolationFixture.A.BranchId);
        var empty = await Read();
        await api.ResetAsync();

        var rows = gets.Select((d, i) =>
        {
            string N(Reply x) => Stable(x.Text);
            var verdict = !first[i].Ok || N(first[i]) != N(again[i]) ? "NOT VERIFIED"
                : N(first[i]) != N(alone[i]) ? "FAIL"
                : N(first[i]) != N(empty[i]) ? "PASS" : "NOT VERIFIED";
            var note = !first[i].Ok ? $"{first[i].Status} {Short(first[i].Text)}" : N(first[i]) != N(again[i]) ? "answer differs between identical calls"
                : verdict == "FAIL" ? Difference(N(first[i]), N(alone[i])) : verdict == "PASS" ? "" : "same answer with no data at all";
            return $"{verdict}\t{EndpointProbe.Key(d)}\t{note}";
        }).ToList();
        Save(ShardName + "coverage-independence.tsv", rows);
        Assert.True(!rows.Any(x => x.StartsWith("FAIL")), "Depends on other branches:\n" + string.Join("\n", rows.Where(x => x.StartsWith("FAIL"))));
    }

    /// <summary>Clock times and PDF creation stamps change on every call.</summary>
    private static string Stable(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?(Z|[+-]\d\d:\d\d)?", "<time>");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\(D:\d+[^)]*\)", "<time>");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"/ID\s*\[[^\]]*\]|<xmp:[^>]*>[^<]*|uuid:[0-9a-f-]+", "<id>");
        return s;
    }

    private static string Difference(string a, string b)
    {
        var i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        var from = Math.Max(0, i - 60);
        return Short("with: " + a[from..Math.Min(a.Length, i + 60)]) + " / without: " + Short(b[Math.Min(from, b.Length)..Math.Min(b.Length, i + 60)]);
    }

    private async Task Sweep(Func<ApiDescription, bool> filter, string file)
    {
        var rows = new List<string>();
        var fails = new List<string>();
        var a = api.AdminOf(IsolationFixture.A);
        await api.ResetAsync();
        var links0 = await api.CrossBranchLinks();
        foreach (var d in Shard(api.Endpoints().Where(filter)))
        {
            var why = new List<string>();
            var statuses = new List<int>();
            foreach (var t in new[] { IsolationFixture.B, IsolationFixture.Main })
                foreach (var spoof in new[] { false, true })
                {
                    var write = d.HttpMethod != "GET";
                    var before = await api.Snapshot(t.BranchId);
                    var r = await api.Send(d.HttpMethod!, EndpointProbe.Url(d, t, spoof ? t.BranchId : null), a, EndpointProbe.Body(d, t), spoof ? t.BranchId : null);
                    statuses.Add(r.Status);
                    if (write) await Task.Delay(50); // work queued by the request
                    var label = $"{t.Marker}{(spoof ? "+spoofed branch" : "")}";
                    if (EndpointProbe.Leaks(d, r.Text, t)) why.Add($"{label}: response contains other branch's data ({r.Status})");
                    var after = await api.Snapshot(t.BranchId);
                    var changed = after.Where(x => before[x.Key] != x.Value).Select(x => x.Key).ToList();
                    if (changed.Count > 0) why.Add($"{label}: changed other branch's {string.Join(",", changed)} ({r.Status})");
                    var links = (await api.CrossBranchLinks()).Where(x => links0.GetValueOrDefault(x.Key) != x.Value).Select(x => x.Key).ToList();
                    if (links.Count > 0) why.Add($"{label}: saved cross-branch link {string.Join(",", links)} ({r.Status})");
                    if (write) await api.ResetAsync();
                }

            // The caller's own row, with another branch's ids in the body.
            if (d.HttpMethod != "GET" && d.RelativePath!.Contains('{') && d.ParameterDescriptions.Any(p => p.Source.Id == "Body"))
            {
                var t = IsolationFixture.B;
                var before = await api.Snapshot(t.BranchId);
                var r = await api.Send(d.HttpMethod!, EndpointProbe.Url(d, IsolationFixture.A), a, EndpointProbe.Body(d, t));
                await Task.Delay(50);
                var after = await api.Snapshot(t.BranchId);
                if (EndpointProbe.Leaks(d, r.Text, t)) why.Add($"own row + foreign ids: response contains other branch's data ({r.Status})");
                var changed = after.Where(x => before[x.Key] != x.Value).Select(x => x.Key).ToList();
                if (changed.Count > 0) why.Add($"own row + foreign ids: changed other branch's {string.Join(",", changed)} ({r.Status})");
                var links = (await api.CrossBranchLinks()).Where(x => links0.GetValueOrDefault(x.Key) != x.Value).Select(x => x.Key).ToList();
                if (links.Count > 0) why.Add($"own row + foreign ids: saved cross-branch link {string.Join(",", links)} ({r.Status})");
                await api.ResetAsync();
            }

            var c = await api.Send(d.HttpMethod!, EndpointProbe.Url(d, IsolationFixture.B), api.AdminOf(IsolationFixture.B), EndpointProbe.Body(d, IsolationFixture.B));
            if (d.HttpMethod != "GET") await api.ResetAsync();
            // For reads, the control must also prove that the owner really gets marked data back.
            // "Not found" for branch A while the owner gets past the lookup (even to a business rule) is proof too.
            var hidden = statuses.All(x => x is 401 or 403 or 404) && c.Status is not (0 or 401 or 403 or 404 or >= 500);
            var control = hidden || c.Ok && (d.HttpMethod != "GET" || EndpointProbe.Leaks(d, c.Text, IsolationFixture.B));
            var verdict = why.Count > 0 ? "FAIL" : control ? "PASS" : "NOT VERIFIED";
            rows.Add($"{verdict}\t{EndpointProbe.Key(d)}\t{EndpointProbe.Action(d)}\t{string.Join("/", statuses)}\towner={c.Status}{(c.Ok ? " ok" : " " + Short(c.Text))}\t{string.Join(" | ", why)}");
            if (why.Count > 0) fails.Add($"{EndpointProbe.Key(d)}: {string.Join(" | ", why)}");
        }
        Save(ShardName + file, rows);
        Assert.True(fails.Count == 0, "Isolation broken:\n" + string.Join("\n", fails));
    }

    // OHDA_SHARD=2/4 runs the second quarter of the endpoints, so parts can run side by side.
    private static readonly int[]? Part = Environment.GetEnvironmentVariable("OHDA_SHARD")?.Split('/').Select(int.Parse).ToArray();
    private static string ShardName => Part == null ? "" : $"{Part[0]}of{Part[1]}-";
    private static IEnumerable<ApiDescription> Shard(IEnumerable<ApiDescription> all) => Part == null ? all : all.Where((_, i) => i % Part[1] == Part[0] - 1);

    private static string Short(string s) { s = s.Replace('\n', ' ').Replace('\t', ' ').Replace('\r', ' '); return s.Length > 160 ? s[..160] : s; }

    private void Save(string name, IEnumerable<string> lines)
    {
        var text = string.Join("\n", lines);
        output.WriteLine(text);
        if (Environment.GetEnvironmentVariable("OHDA_COVERAGE_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, name), text, Encoding.UTF8);
        }
    }
}
