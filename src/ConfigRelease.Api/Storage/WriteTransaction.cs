using System.Data;
using System.Text.Json;
using ConfigRelease.Api.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Storage;

/// <summary>Результат шага команды: что ответить клиенту и сохранять ли изменения.</summary>
public readonly record struct CommandOutcome(IResult Result, bool Commit)
{
    public static CommandOutcome Save(IResult result) => new(result, true);
    public static CommandOutcome Discard(IResult result) => new(result, false);
}

/// <summary>
/// Одна команда - одна транзакция SQLite, открытая через BEGIN IMMEDIATE (D-02).
/// Право записи берётся до чтения прав и состояния, поэтому окончательные проверки
/// внутри команды видят то же состояние, в которое она пишет.
/// Если право записи не освободилось за Default Timeout строки подключения, ответ 503.
/// Используется командами O4, O5, O6, O8, O11.
/// </summary>
public static class WriteTransaction
{
    public static async Task<IResult> RunAsync(
        AppDbContext db, Func<CancellationToken, Task<CommandOutcome>> command, CancellationToken ct)
    {
        try
        {
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                var connection = (SqliteConnection)db.Database.GetDbConnection();
                // deferred: false - это BEGIN IMMEDIATE.
                await using var transaction = connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
                await db.Database.UseTransactionAsync(transaction, ct);

                var outcome = await command(ct);
                if (outcome.Commit)
                {
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                }
                else
                {
                    await transaction.RollbackAsync(ct);
                    db.ChangeTracker.Clear();
                }
                return outcome.Result;
            }
            finally
            {
                await db.Database.UseTransactionAsync(null, ct);
                await db.Database.CloseConnectionAsync();
            }
        }
        catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6) // SQLITE_BUSY, SQLITE_LOCKED
        {
            db.ChangeTracker.Clear();
            return ApiErrors.DatabaseBusy();
        }
    }
}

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
