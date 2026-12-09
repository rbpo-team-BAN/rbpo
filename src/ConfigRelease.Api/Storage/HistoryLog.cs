using System.Text.Json;
using ConfigRelease.Api.Http;

namespace ConfigRelease.Api.Storage;

/// <summary>Добавление записей истории. Время задаёт сервер, исполнитель - из токена (SR-10).</summary>
public static class HistoryLog
{
    public static HistoryEntry Add(
        AppDbContext db, TimeProvider time, string configId, long? envId, long? proposalId,
        long actorId, string eventType, object details)
    {
        var entry = new HistoryEntry
        {
            ConfigId = configId,
            EnvId = envId,
            ProposalId = proposalId,
            ActorId = actorId,
            CreatedAt = time.GetUtcNow().UtcDateTime,
            EventType = eventType,
            DetailsJson = JsonSerializer.Serialize(details, ApiJson.Options),
        };
        db.History.Add(entry);
        return entry;
    }
}
