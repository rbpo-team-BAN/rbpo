using System.Data;
using ConfigRelease.Api.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Storage;

/// <summary>
/// Одна команда - одна транзакция SQLite, открытая через BEGIN IMMEDIATE (D-02).
/// Право записи берётся до чтения прав и состояния, поэтому окончательные проверки
/// внутри команды видят то же состояние, в которое она пишет.
/// Если право записи не освободилось за 5 секунд (DefaultTimeout, задаётся в Program.cs), ответ 503.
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
