using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Endpoints;

/// <summary>Решения по сохранённым предложениям: апрув, отклонение и отзыв.</summary>
public static class ProposalDecisions
{
    private enum Action { Approve, Reject, Withdraw }

    public static void MapProposalDecisions(this IEndpointRouteBuilder app)
    {
        app.MapPost("/proposals/approve", (HttpRequest r, AppDbContext db, Access access, TimeProvider time, CancellationToken ct) =>
            Handle(r, db, access, time, Action.Approve, ct)).ForUsers().JsonBody<ProposalIdRequest>().Produces<ProposalDto>().WithSummary("O5. Одобрить предложение");
        app.MapPost("/proposals/reject", (HttpRequest r, AppDbContext db, Access access, TimeProvider time, CancellationToken ct) =>
            Handle(r, db, access, time, Action.Reject, ct)).ForUsers().JsonBody<RejectRequest>().Produces<ProposalDto>().WithSummary("O6. Отклонить предложение");
        app.MapPost("/proposals/withdraw", (HttpRequest r, AppDbContext db, Access access, TimeProvider time, CancellationToken ct) =>
            Handle(r, db, access, time, Action.Withdraw, ct)).ForUsers().JsonBody<ProposalIdRequest>().Produces<ProposalDto>().WithSummary("O11. Отозвать предложение");
    }

    private static async Task<IResult> Handle(HttpRequest request, AppDbContext db, Access access,
        TimeProvider time, Action action, CancellationToken ct)
    {
        long id;
        string? reason = null;
        if (action == Action.Reject)
        {
            var (body, error) = await JsonBody.ReadAsync<RejectRequest>(request, ct);
            if (body is null)
            {
                return error ?? throw new InvalidOperationException("Missing request validation result.");
            }
            id = body.ProposalId;
            reason = body.Reason.Trim();
        }
        else
        {
            var (body, error) = await JsonBody.ReadAsync<ProposalIdRequest>(request, ct);
            if (body is null)
            {
                return error ?? throw new InvalidOperationException("Missing request validation result.");
            }
            id = body.ProposalId;
        }

        var actor = request.HttpContext.GetSender().Id;
        return await WriteTransaction.RunAsync(db, async token =>
        {
            var rows = from proposal in db.Proposals
                       join pair in access.ReadablePairs(actor) on proposal.EnvId equals pair.Id
                       where proposal.Id == id
                       select new { Proposal = proposal, Pair = pair };
            var row = await rows.SingleOrDefaultAsync(token);
            if (row is null)
            {
                return CommandOutcome.Discard(ApiErrors.NotFound());
            }

            var p = row.Proposal;
            var withdraw = action == Action.Withdraw;
            var allowed = withdraw ? access.EditablePairs(actor) : access.DecidablePairs(actor);
            if (!await allowed.AnyAsync(pair => pair.Id == p.EnvId, token)
                || (withdraw && p.AuthorId != actor)
                || (action == Action.Approve && row.Pair.Env == Env.Prod && p.AuthorId == actor))
            {
                return CommandOutcome.Discard(ApiErrors.Forbidden());
            }

            if (p.Status != ProposalStatus.InReview)
            {
                return CommandOutcome.Discard(ApiErrors.Error(409, "proposal_finalized"));
            }

            if (action == Action.Approve)
            {
                return await Publication.ApplyAsync(db, row.Pair, p, actor, time, token);
            }

            p.Status = ProposalStatus.Rejected;
            p.DecidedBy = actor;
            p.DecidedAt = time.GetUtcNow().UtcDateTime;
            p.ReasonCode = withdraw ? ReasonCodes.kWithdrawn : ReasonCodes.kManualRejection;
            p.ReasonText = reason;
            HistoryLog.Add(db, time, row.Pair.ConfigId, p.EnvId, p.Id, actor,
                withdraw ? EventTypes.kProposalWithdrawn : EventTypes.kProposalRejected,
                withdraw ? new { proposalId = id } : (object)new { proposalId = id, reason });
            return CommandOutcome.Save(Results.Json(p.ToDto(), ApiJson.Options));
        }, ct);
    }
}
