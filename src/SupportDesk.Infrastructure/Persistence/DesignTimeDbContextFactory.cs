using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SupportDesk.Infrastructure.Persistence;

/// <summary>Used only by `dotnet ef` at design time to create migrations.
/// The connection string is not used to talk to a real database when adding migrations.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SupportDeskDbContext>
{
    public SupportDeskDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("SUPPORTDESK_MIGRATIONS_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=supportdesk;Username=supportdesk;Password=supportdesk";
        var options = new DbContextOptionsBuilder<SupportDeskDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new SupportDeskDbContext(options);
    }
}
