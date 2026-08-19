using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Services;
using SupportDesk.Domain.Services;

namespace SupportDesk.Infrastructure.Persistence;

/// <summary>PostgreSQL-backed ticket number generator using an atomic upsert,
/// which is safe under concurrent ticket creation across processes.</summary>
public class TicketNumberGenerator : ITicketNumberGenerator
{
    private readonly SupportDeskDbContext _db;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public TicketNumberGenerator(SupportDeskDbContext db, IClock clock, SettingsService settings)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
    }

    public async Task<string> NextAsync(CancellationToken ct)
    {
        var prefix = await _settings.GetTicketPrefixAsync(ct);
        var year = _clock.UtcNow.Year;

        var connection = _db.Database.GetDbConnection();
        var wasOpen = connection.State == ConnectionState.Open;
        if (!wasOpen)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO "TicketSequences" ("Year", "LastValue") VALUES (@year, 1)
                ON CONFLICT ("Year") DO UPDATE SET "LastValue" = "TicketSequences"."LastValue" + 1
                RETURNING "LastValue"
                """;
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@year";
            parameter.Value = year;
            command.Parameters.Add(parameter);
            if (_db.Database.CurrentTransaction?.GetDbTransaction() is DbTransaction tx)
            {
                command.Transaction = tx;
            }

            var value = (long)(await command.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("Ticket sequence returned no value."));
            return TicketNumberFormatter.Format(prefix, year, value);
        }
        finally
        {
            if (!wasOpen)
            {
                await connection.CloseAsync();
            }
        }
    }
}
