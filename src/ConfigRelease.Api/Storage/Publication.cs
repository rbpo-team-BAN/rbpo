using System.Text.Json;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Schema;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Storage;

internal static class Publication
{
    // Вызывается внутри BEGIN IMMEDIATE после проверки прав и статуса.
    internal static async Task<CommandOutcome> ApplyAsync(AppDbContext db, ConfigEnv pair, Proposal draft,
        long actor, TimeProvider time, CancellationToken ct)
    {
        var current = await db.CurrentPublications.SingleAsync(x => x.EnvId == pair.Id, ct);
        var previous = await db.Versions.SingleAsync(x => x.EnvId == pair.Id && x.Number == current.VersionNumber, ct);
        var marks = await db.FieldMarks.Where(x => x.EnvId == pair.Id).ToDictionaryAsync(x => x.FieldName, ct);
        var (schema, invalidSchema) = SchemaParser.Parse(Mapping.ParseJson(previous.SchemaJson));
        if (schema is null)
        {
            throw new InvalidOperationException(invalidSchema?.ToString());
        }

        var changes = Mapping.ParseJson(draft.ChangesJson);
        var conflict = Conflict(draft, changes, marks);
        if (conflict is not null)
        {
            RejectConflict(draft, conflict, null, current.VersionNumber);
            return CommandOutcome.Save(ApiErrors.Error(409, ReasonCodes.kFieldConflict, conflict.FieldName));
        }

        var values = Overlay(Mapping.ParseJson(previous.ValuesJson), changes);
        var invalid = SnapshotValidator.Validate(schema, values);
        if (invalid is not null)
        {
            return CommandOutcome.Discard(ApiErrors.Error(422, invalid.Code, invalid.Field, invalid.Rule));
        }

        var version = checked(current.VersionNumber + 1);
        db.Versions.Add(new ConfigVersion { EnvId = pair.Id, Number = version, ValuesJson = values.GetRawText(),
            SchemaJson = previous.SchemaJson, PublishedBy = actor, PublishedAt = time.GetUtcNow().UtcDateTime });
        current.VersionNumber = version;
        foreach (var change in changes.EnumerateObject())
        {
            if (!marks.TryGetValue(change.Name, out var mark))
            {
                mark = new FieldMark { EnvId = pair.Id, FieldName = change.Name };
                db.FieldMarks.Add(mark);
                marks.Add(change.Name, mark);
            }
            mark.LastChangedVersion = version;
        }
        draft.Status = ProposalStatus.Applied;
        draft.DecidedAt = time.GetUtcNow().UtcDateTime;
        draft.DecidedBy = actor;
        draft.AppliedVersion = version;
        HistoryLog.Add(db, time, pair.ConfigId, pair.Id, draft.Id, actor, EventTypes.kProposalApplied,
            new { proposalId = draft.Id, version, changes });

        var pending = await db.Proposals.Where(p => p.EnvId == pair.Id && p.Id != draft.Id &&
            p.Status == ProposalStatus.InReview).OrderBy(p => p.Id).ToListAsync(ct);
        foreach (var other in pending)
        {
            var delta = Mapping.ParseJson(other.ChangesJson);
            var changed = Conflict(other, delta, marks);
            if (changed is not null)
            {
                RejectConflict(other, changed, draft.Id, version);
                continue;
            }
            var violation = SnapshotValidator.Validate(schema, Overlay(values, delta));
            if (violation is not null)
            {
                Reject(other, ReasonCodes.kSchemaInvalid, violation.Rule, EventTypes.kProposalSchemaInvalid,
                    new { proposalId = other.Id, rule = violation.Rule, triggeredByProposalId = draft.Id, version });
            }
        }

        return CommandOutcome.Save(Results.Json(draft.ToDto(), ApiJson.Options));

        void RejectConflict(Proposal p, FieldMark mark, long? triggeredByProposalId, int checkedVersion)
        {
            Reject(p, ReasonCodes.kFieldConflict, $"{mark.FieldName}: версия {mark.LastChangedVersion}",
                EventTypes.kProposalConflict, new { proposalId = p.Id, field = mark.FieldName,
                    changedInVersion = mark.LastChangedVersion, triggeredByProposalId, checkedVersion });
        }

        void Reject(Proposal p, string code, string? reason, string eventType, object details)
        {
            p.Status = ProposalStatus.Rejected;
            p.DecidedAt = time.GetUtcNow().UtcDateTime;
            p.DecidedBy = actor;
            p.ReasonCode = code;
            p.ReasonText = reason;
            HistoryLog.Add(db, time, pair.ConfigId, pair.Id, p.Id, actor, eventType, details);
        }
    }

    private static FieldMark? Conflict(Proposal p, JsonElement changes, Dictionary<string, FieldMark> marks)
    {
        foreach (var field in changes.EnumerateObject())
        {
            if (marks.TryGetValue(field.Name, out var mark) && mark.LastChangedVersion > p.BaseVersion)
            {
                return mark;
            }
        }
        return null;
    }

    private static JsonElement Overlay(JsonElement snapshot, JsonElement changes)
    {
        var values = snapshot.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        foreach (var field in changes.EnumerateObject())
        {
            values[field.Name] = field.Value.GetProperty("new");
        }
        return JsonSerializer.SerializeToElement(values);
    }
}
