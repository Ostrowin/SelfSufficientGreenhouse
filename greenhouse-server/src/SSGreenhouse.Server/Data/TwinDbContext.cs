using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Data;

public class TwinDbContext(DbContextOptions<TwinDbContext> options) : DbContext(options)
{
    public DbSet<TwinEvent> Events => Set<TwinEvent>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var e = model.Entity<TwinEvent>();
        e.ToTable("events");
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.CultivationId);
        e.HasIndex(x => x.Type);
        e.HasIndex(x => x.Ts);
    }
}
