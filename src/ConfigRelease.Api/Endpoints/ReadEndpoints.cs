using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Endpoints;

public sealed record VersionView(
    int Number, DateTime CreatedAt, int? CreatedBy, bool IsCurrent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Values);

public sealed record ProposalView(
    int Id, int AuthorId, int BaseVersion, JsonElement Changes, string Status, string? Reason,
    DateTime CreatedAt, DateTime? DecidedAt, int? DecidedBy);

public sealed record HistoryView(int Id, string Action, int ActorId, DateTime At, JsonElement Details);

/// <summary>Чтение O1–O3 и выдача потребителю O10.</summary>
public static class ReadEndpoints
{
    public static void MapReadEndpoints(this IEndpointRouteBuilder app)
    {
        var pair = app.MapGroup("/configs/{c}/envs/{e}");

        pair.MapGet("/versions", async (string c, string e, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var found = await ReadablePairAsync(db, user, c, e, ct);
            if (found is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var versions = await db.Versions.AsNoTracking().Where(v => v.PairId == found.Id)
                .OrderBy(v => v.Number).ToListAsync(ct);
            return Results.Ok(versions.Select(v => ToView(v, found, withValues: false)));
        });

        pair.MapGet("/versions/{n:int}", async (string c, string e, int n, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var found = await ReadablePairAsync(db, user, c, e, ct);
            if (found is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            // Объект ищется по номеру и паре вместе (D-04).
            var version = await db.Versions.AsNoTracking().SingleOrDefaultAsync(v => v.PairId == found.Id && v.Number == n, ct);
            return version is null ? Results.NotFound() : Results.Ok(ToView(version, found, withValues: true));
        });

        pair.MapGet("/proposals", async (string c, string e, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var found = await ReadablePairAsync(db, user, c, e, ct);
            if (found is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var proposals = await db.Proposals.AsNoTracking().Where(p => p.PairId == found.Id)
                .OrderBy(p => p.Id).ToListAsync(ct);
            return Results.Ok(proposals.Select(ToView));
        });

        pair.MapGet("/proposals/{id:int}", async (string c, string e, int id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var found = await ReadablePairAsync(db, user, c, e, ct);
            if (found is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var proposal = await db.Proposals.AsNoTracking().SingleOrDefaultAsync(p => p.PairId == found.Id && p.Id == id, ct);
            return proposal is null ? Results.NotFound() : Results.Ok(ToView(proposal));
        });

        pair.MapGet("/history", async (string c, string e, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var found = await ReadablePairAsync(db, user, c, e, ct);
            if (found is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var entries = await db.History.AsNoTracking().Where(h => h.PairId == found.Id)
                .OrderBy(h => h.Id).ToListAsync(ct);
            return Results.Ok(entries.Select(h => new HistoryView(h.Id, h.Action, h.ActorId, h.At, Json(h.DetailsJson))));
        });

        app.MapGet("/consumer/configs/{c}/envs/{e}", async (string c, string e, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var found = await Access.FindPairAsync(db, c, e, ct);
            if (found is null || !await Access.IsClientOfPairAsync(db, user.GetSender(), found, ct))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var current = await db.Versions.AsNoTracking()
                .SingleAsync(v => v.PairId == found.Id && v.Number == found.CurrentVersion, ct);
            return Results.Text(ConsumerYaml.Write(current.ValuesJson), "application/yaml");
        });
    }

    /// <summary>Пара, которую отправитель может читать. Если пары или прав нет, возвращает null.</summary>
    private static async Task<Pair?> ReadablePairAsync(AppDbContext db, ClaimsPrincipal user, string c, string e, CancellationToken ct)
    {
        var pair = await Access.FindPairAsync(db, c, e, ct);
        return pair is not null && await Access.CanReadPairAsync(db, user.GetSender(), pair, ct) ? pair : null;
    }

    private static VersionView ToView(ConfigVersion v, Pair pair, bool withValues) =>
        new(v.Number, v.CreatedAt, v.CreatedBy, v.Number == pair.CurrentVersion, withValues ? Json(v.ValuesJson) : null);

    private static ProposalView ToView(Proposal p) =>
        new(p.Id, p.AuthorId, p.BaseVersion, Json(p.ChangesJson), StatusName(p.Status), p.Reason,
            p.CreatedAt, p.DecidedAt, p.DecidedBy);

    private static string StatusName(ProposalStatus status) => status switch
    {
        ProposalStatus.InReview => "in_review",
        ProposalStatus.Applied => "applied",
        _ => "rejected",
    };

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
