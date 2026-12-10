using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConfigRelease.Tests;

public sealed class ProposalDecisionTests : IDisposable
{
    private readonly TestHost host = TestHost.CreateSeeded();
    private const string TimeoutChange = """{"requestTimeoutSeconds":{"old":30,"new":31}}""";
    public void Dispose() => host.Dispose();

    private Task<HttpResponseMessage> Decide(long id, string user = "alice", string action = "approve") =>
        host.UserClient(user).PostJsonAsync("/proposals/" + action, new { proposalId = id, reason = "  пересмотреть  " });

    private JsonElement Current(string config, Env env)
    {
        var id = host.EnvId(config, env);
        return host.WithDb(db => JsonDocument.Parse((from version in db.Versions
            join pub in db.CurrentPublications on new { version.EnvId, version.Number } equals new { pub.EnvId, Number = pub.VersionNumber }
            where pub.EnvId == id select version.ValuesJson).Single()).RootElement.Clone());
    }

    [Fact]
    public async Task D04_P2_Prod_self_approval_is_forbidden_even_for_admin()
    {
        var admin = host.UserId("admin");
        host.WithDb(db => { db.Editors.Add(new Editor { UserId = admin, ConfigId = "checkout" }); return db.SaveChanges(); });
        await (await host.UserClient("admin").PostJsonAsync("/approvers/add", new { configId = "checkout", userId = admin })).AssertStatusAsync(HttpStatusCode.OK);
        var aliceDraft = host.AddProposal("checkout", Env.Prod, "alice");
        var adminDraft = host.AddProposal("checkout", Env.Prod, "admin", TimeoutChange);
        var before = host.StateSnapshot();
        await (await Decide(aliceDraft)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await Decide(adminDraft, "admin")).AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(before, host.StateSnapshot());
        await (await Decide(aliceDraft, "admin")).AssertStatusAsync(HttpStatusCode.OK);
        await (await Decide(adminDraft)).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task D04_P4_Removed_approver_loses_both_decisions_with_same_token()
    {
        var id = host.AddProposal("checkout", Env.Prod, "bob");
        var alice = host.UserClient("alice");
        await (await host.UserClient("admin").PostJsonAsync("/approvers/remove",
            new { configId = "checkout", userId = host.UserId("alice") })).AssertStatusAsync(HttpStatusCode.OK);
        var before = host.StateSnapshot();
        await (await alice.PostJsonAsync("/proposals/approve", new { proposalId = id })).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await alice.PostJsonAsync("/proposals/reject", new { proposalId = id, reason = "проверка" })).AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(before, host.StateSnapshot());
    }

    [Fact]
    public async Task D04_P3_Approve_uses_only_stored_pair_and_changes()
    {
        var dev = host.AddProposal("checkout", Env.Dev, "alice");
        var prod = host.AddProposal("checkout", Env.Prod, "bob");
        await (await host.UserClient("alice").PostJsonAsync("/proposals/approve",
            new { proposalId = dev, environment = "prod" })).AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(3, Current("checkout", Env.Prod).GetProperty("retryCount").GetInt32());
        Assert.Equal(4, Current("checkout", Env.Dev).GetProperty("retryCount").GetInt32());
        await (await host.UserClient("alice").PostJsonAsync("/proposals/approve",
            new { proposalId = prod, changes = new { retryCount = new { @new = 9 } } })).AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(4, Current("checkout", Env.Prod).GetProperty("retryCount").GetInt32());
    }

    [Theory]
    [InlineData(Env.Prod)]
    [InlineData(Env.Dev)]
    public async Task D04_P5_Only_author_with_editor_rights_can_withdraw(Env env)
    {
        var id = host.AddProposal("checkout", env, "bob");
        var before = host.StateSnapshot();
        await (await Decide(id, "alice", "withdraw")).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await Decide(id, "carol", "withdraw")).AssertStatusAsync(env == Env.Prod ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound);
        await (await Decide(id, "dave", "withdraw")).AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(before, host.StateSnapshot());
        var response = await Decide(id, "bob", "withdraw");
        await response.AssertStatusAsync(HttpStatusCode.OK);
        var body = await response.JsonAsync();
        Assert.Equal("withdrawn", body.GetProperty("reasonCode").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("reasonText").ValueKind);
        Assert.Equal("proposal_withdrawn", host.WithDb(db => db.History.OrderBy(h => h.Id).Last().EventType));
        var applied = host.AddProposal("checkout", env, "bob");
        await (await Decide(applied)).AssertStatusAsync(HttpStatusCode.OK);
        await (await Decide(applied, "bob", "withdraw")).AssertStatusAsync(HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    [InlineData("withdraw")]
    public async Task Errors_follow_request_order(string action)
    {
        var path = "/proposals/" + action;
        var anonymous = host.ClientFor(null);
        var service = host.ServiceClient("checkout-dev-app");
        var user = host.UserClient("bob");
        await (await anonymous.PostRawAsync(path, "{", "text/plain")).AssertStatusAsync(HttpStatusCode.Unauthorized);
        await (await service.PostRawAsync(path, "{", "text/plain")).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await user.PostRawAsync(path, "{", "text/plain")).AssertStatusAsync(HttpStatusCode.UnsupportedMediaType);
        await (await user.PostRawAsync(path, new string('x', 16385))).AssertStatusAsync(HttpStatusCode.RequestEntityTooLarge);
        await (await user.PostRawAsync(path, "{")).AssertStatusAsync(HttpStatusCode.BadRequest);
        await (await Decide(99999, "bob", action)).AssertStatusAsync(HttpStatusCode.NotFound);
        var id = host.AddProposal("checkout", Env.Prod, "alice");
        await (await Decide(id, "bob", action)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await Decide(id, "dave", action)).AssertStatusAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Approve_busy_database_returns_503_without_changes()
    {
        var id = host.AddProposal("checkout", Env.Prod, "bob");
        var before = host.StateSnapshot();
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={host.DbPath}");
        connection.Open();
        using var tx = connection.BeginTransaction(deferred: false);
        var response = await Decide(id);
        await response.AssertStatusAsync(HttpStatusCode.ServiceUnavailable);
        Assert.Equal("database_busy", await response.ErrorCodeAsync());
        tx.Rollback();
        Assert.Equal(before, host.StateSnapshot());
    }

    [Fact]
    public async Task Rejection_validates_reason_and_records_actor()
    {
        var id = host.AddProposal("checkout", Env.Prod, "alice");
        var client = host.UserClient("alice");
        await (await client.PostJsonAsync("/proposals/reject", new { proposalId = id, reason = " " })).AssertStatusAsync(HttpStatusCode.BadRequest);
        var result = await Decide(id, "alice", "reject");
        await result.AssertStatusAsync(HttpStatusCode.OK);
        var body = await result.JsonAsync();
        Assert.Equal("manual_rejection", body.GetProperty("reasonCode").GetString());
        Assert.Equal("пересмотреть", body.GetProperty("reasonText").GetString());
        Assert.Equal(host.UserId("alice"), body.GetProperty("decidedBy").GetInt64());
        await (await Decide(id, "alice", "reject")).AssertStatusAsync(HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task D02_P1_Disjoint_changes_survive_both_orders(bool reverse)
    {
        var first = host.AddProposal("checkout", Env.Prod, "bob");
        var second = host.AddProposal("checkout", Env.Prod, "bob", TimeoutChange);
        if (reverse) (first, second) = (second, first);
        await (await Decide(first)).AssertStatusAsync(HttpStatusCode.OK);
        await (await Decide(second)).AssertStatusAsync(HttpStatusCode.OK);
        AssertPublishedBoth();
    }

    private void AssertPublishedBoth()
    {
        var values = Current("checkout", Env.Prod);
        Assert.Equal(4, values.GetProperty("retryCount").GetInt32());
        Assert.Equal(31, values.GetProperty("requestTimeoutSeconds").GetInt32());
        var env = host.EnvId("checkout", Env.Prod);
        Assert.Equal(new[] { 1, 2, 3 }, host.WithDb(db => db.Versions.Where(v => v.EnvId == env).OrderBy(v => v.Number).Select(v => v.Number).ToArray()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task D02_P1_Concurrent_approvals(bool disjoint)
    {
        var first = host.AddProposal("checkout", Env.Prod, "bob");
        var second = host.AddProposal("checkout", Env.Prod, "bob", disjoint ? TimeoutChange : """{"retryCount":{"old":3,"new":6}}""");
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<HttpStatusCode> Approve(long id) { await start.Task; return (await Decide(id)).StatusCode; }
        var a = Approve(first);
        var b = Approve(second);
        start.SetResult();
        var codes = await Task.WhenAll(a, b);
        if (disjoint)
        {
            Assert.All(codes, code => Assert.Equal(HttpStatusCode.OK, code));
            AssertPublishedBoth();
        }
        else
        {
            Assert.Contains(HttpStatusCode.OK, codes);
            Assert.Contains(HttpStatusCode.Conflict, codes);
            Assert.Equal(1, host.WithDb(db => db.Proposals.Count(p => p.ReasonCode == ReasonCodes.kFieldConflict)));
        }
    }

    [Fact]
    public async Task D02_P1_Field_changed_then_restored_still_conflicts()
    {
        var id = host.AddProposal("checkout", Env.Prod, "bob");
        await (await Decide(id)).AssertStatusAsync(HttpStatusCode.OK);
        var restore = host.AddProposal("checkout", Env.Prod, "bob", """{"retryCount":{"old":4,"new":3}}""", baseVersion: 2);
        await (await Decide(restore)).AssertStatusAsync(HttpStatusCode.OK);
        var stale = host.AddProposal("checkout", Env.Prod, "bob");
        var response = await Decide(stale);
        await response.AssertStatusAsync(HttpStatusCode.Conflict);
        Assert.Equal("field_conflict", await response.ErrorCodeAsync());
        Assert.Equal(3, Current("checkout", Env.Prod).GetProperty("retryCount").GetInt32());
        Assert.Equal(ReasonCodes.kFieldConflict, host.WithDb(db => db.Proposals.Single(p => p.Id == stale).ReasonCode));
    }

    [Fact]
    public async Task D02_P2_Recheck_other_drafts_against_new_snapshot()
    {
        var first = host.AddProposal("payments", Env.Prod, "erin", """{"minPoolSize":{"old":5,"new":8}}""");
        var second = host.AddProposal("payments", Env.Prod, "erin", """{"maxPoolSize":{"old":10,"new":6}}""");
        await (await Decide(first, "dave")).AssertStatusAsync(HttpStatusCode.OK);
        var entry = host.WithDb(db => db.History.Single(h => h.ProposalId == second && h.EventType == EventTypes.kProposalSchemaInvalid));
        var details = JsonDocument.Parse(entry.DetailsJson).RootElement;
        Assert.Equal(first, details.GetProperty("triggeredByProposalId").GetInt64());
        Assert.Equal(2, details.GetProperty("version").GetInt32());
        Assert.Equal("lessOrEqual:minPoolSize:maxPoolSize", details.GetProperty("rule").GetString());
        var finalized = await Decide(second, "dave");
        await finalized.AssertStatusAsync(HttpStatusCode.Conflict);
        Assert.Equal("proposal_finalized", await finalized.ErrorCodeAsync());
    }

    [Fact]
    public async Task D02_P2_Oversize_full_snapshot_leaves_draft_open()
    {
        var changes = JsonSerializer.Serialize(new { bannerText = new { old = (string?)null, @new = new string('x', 16300) } });
        var id = host.AddProposal("checkout", Env.Dev, "alice", changes);
        var before = host.StateSnapshot();
        var result = await Decide(id);
        await result.AssertStatusAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("size", (await result.JsonAsync()).GetProperty("rule").GetString());
        Assert.Equal(before, host.StateSnapshot());
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    [InlineData("withdraw")]
    [InlineData("remove")]
    public async Task D02_P3_History_failure_rolls_back_whole_command(string action)
    {
        var id = host.AddProposal("checkout", Env.Dev, "alice");
        var before = host.StateSnapshot();
        host.WithDb(db => db.Database.ExecuteSqlRaw("CREATE TRIGGER fail_history BEFORE INSERT ON history BEGIN SELECT RAISE(ABORT,'test history write'); END"));
        var result = action == "remove"
            ? await host.UserClient("admin").PostJsonAsync("/approvers/remove", new { configId = "checkout", userId = host.UserId("alice") })
            : await Decide(id, "alice", action);
        await result.AssertStatusAsync(HttpStatusCode.InternalServerError);
        Assert.Equal(before, host.StateSnapshot());
    }

    // Первый запрос держит BEGIN IMMEDIATE до прихода второго. Отдельные HTTP-запросы используют разные DbContext.
    private sealed class PausedClock : TimeProvider, IDisposable
    {
        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();
        public override DateTimeOffset GetUtcNow()
        {
            Entered.Set();
            if (!Release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return DateTimeOffset.UtcNow;
        }
        public void Dispose() { Entered.Dispose(); Release.Dispose(); }
    }

    [Theory]
    [InlineData("remove", "approve", 200, 403)]
    [InlineData("approve", "remove", 200, 200)]
    [InlineData("withdraw", "approve", 200, 409)]
    [InlineData("approve", "withdraw", 200, 409)]
    public async Task D02_P4_P6_Concurrent_commands_respect_writer_order(string first, string second, int firstCode, int secondCode)
    {
        var id = host.AddProposal("checkout", Env.Prod, "bob");
        using var clock = new PausedClock();
        using var paused = host.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var client = paused.CreateClient();
        HttpRequestMessage Request(string action)
        {
            var user = action switch { "remove" => "admin", "approve" => "alice", _ => "bob" };
            var path = action == "remove" ? "/approvers/remove" : "/proposals/" + action;
            object body = action == "remove" ? new { configId = "checkout", userId = host.UserId("alice") } : new { proposalId = id };
            var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = System.Net.Http.Json.JsonContent.Create(body) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Tokens.Users[user]);
            return req;
        }
        var a = client.SendAsync(Request(first), TestContext.Current.CancellationToken);
        Assert.True(clock.Entered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        var b = client.SendAsync(Request(second), TestContext.Current.CancellationToken);
        clock.Release.Set();
        Assert.Equal(firstCode, (int)(await a).StatusCode);
        Assert.Equal(secondCode, (int)(await b).StatusCode);
        var expected = first == "approve" ? ProposalStatus.Applied : first == "remove" ? ProposalStatus.InReview : ProposalStatus.Rejected;
        Assert.Equal(expected, host.WithDb(db => db.Proposals.Single(p => p.Id == id).Status));
        Assert.Equal(expected == ProposalStatus.InReview ? 0 : 1, host.WithDb(db => db.History.Count(h => h.ProposalId == id && h.EventType != EventTypes.kProposalSubmitted)));
        var envId = host.EnvId("checkout", Env.Prod);
        Assert.Equal(expected == ProposalStatus.Applied ? 2 : 1, host.WithDb(db => db.CurrentPublications.Single(p => p.EnvId == envId).VersionNumber));
    }
}
