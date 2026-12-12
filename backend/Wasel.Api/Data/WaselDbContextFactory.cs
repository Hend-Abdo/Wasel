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
    /// <summary>Same switch as the API: WASEL_PROVIDER=Postgres (default) or SqlServer.</summary>
    public WaselDbContext CreateDbContext(string[] args)
    {
        var provider = Environment.GetEnvironmentVariable("WASEL_PROVIDER") ?? "Postgres";
        var connectionString = Environment.GetEnvironmentVariable("WASEL_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=wasel;Username=wasel;Password=wasel";

        var options = new DbContextOptionsBuilder<WaselDbContext>();
        if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            options.UseSqlServer(connectionString, o => o.MigrationsAssembly(typeof(WaselDbContext).Assembly.FullName));
        else
            options.UseNpgsql(connectionString, o => o.MigrationsAssembly(typeof(WaselDbContext).Assembly.FullName));

        return new WaselDbContext(options.Options);
    }
}
