using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SSGreenhouse.Server.Data;

/// <summary>
/// Lets <c>dotnet ef</c> build a <see cref="TwinDbContext"/> at design time without
/// booting the web host. Migrations use this fixed SQLite connection; the running app
/// still uses the configured connection string from Program.cs.
/// </summary>
public class TwinDbContextFactory : IDesignTimeDbContextFactory<TwinDbContext>
{
    public TwinDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TwinDbContext>()
            .UseSqlite("Data Source=twin.db")
            .Options;
        return new TwinDbContext(options);
    }
}
