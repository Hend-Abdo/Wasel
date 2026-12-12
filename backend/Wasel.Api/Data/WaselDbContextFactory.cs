using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Wasel.Api.Data;

/// <summary>
/// Used by "dotnet ef" so migrations can be generated without starting the web host.
/// The connection string is only needed for commands that reach a database; "migrations add" and
/// "migrations script" work with a placeholder.
/// </summary>
public class WaselDbContextFactory : IDesignTimeDbContextFactory<WaselDbContext>
{
    public WaselDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("WASEL_CONNECTION")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=Wasel;Trusted_Connection=True;TrustServerCertificate=True";

        var options = new DbContextOptionsBuilder<WaselDbContext>()
            .UseSqlServer(connectionString, o => o.MigrationsAssembly(typeof(WaselDbContext).Assembly.FullName))
            .Options;

        return new WaselDbContext(options);
    }
}
