using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Data;

public class TwinDbContext(DbContextOptions<TwinDbContext> options) : DbContext(options)
{
    public DbSet<TwinEvent> Events => Set<TwinEvent>();
    public DbSet<CropProfile> CropProfiles => Set<CropProfile>();
    public DbSet<SensorMetadata> SensorMetadata => Set<SensorMetadata>();
    public DbSet<SafetyRule> SafetyRules => Set<SafetyRule>();
    public DbSet<Greenhouse> Greenhouses => Set<Greenhouse>();
    public DbSet<Cultivation> Cultivations => Set<Cultivation>();
    public DbSet<Crop> Crops => Set<Crop>();
    public DbSet<Harvest> Harvests => Set<Harvest>();
    public DbSet<CultivationImage> CultivationImages => Set<CultivationImage>();
    public DbSet<Observation> Observations => Set<Observation>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        // ===== TwinEvent =====
        var e = model.Entity<TwinEvent>();
        e.ToTable("events");
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.CultivationId);
        e.HasIndex(x => x.Type);
        e.HasIndex(x => x.Ts);
        e.HasIndex(x => new { x.CultivationId, x.Type, x.Id });

        // ===== CropProfile =====
        var cp = model.Entity<CropProfile>();
        cp.ToTable("crop_profiles");
        cp.HasKey(x => new { x.Id, x.Version });
        cp.HasIndex(x => x.Crop);
        cp.HasIndex(x => x.IsActive);
        cp.HasIndex(x => x.CreatedAtUtc);
        cp.Property(x => x.EnvironmentalTargetsJson).HasColumnType("TEXT");
        cp.Property(x => x.IrrigationStrategyJson).HasColumnType("TEXT");
        cp.Property(x => x.NutritionStrategyJson).HasColumnType("TEXT");
        cp.Property(x => x.LightingStrategyJson).HasColumnType("TEXT");
        cp.Property(x => x.GrowthStagesJson).HasColumnType("TEXT");

        // ===== SensorMetadata =====
        var sm = model.Entity<SensorMetadata>();
        sm.ToTable("sensor_metadata");
        sm.HasKey(x => x.SensorId);
        sm.HasIndex(x => x.SensorType);
        sm.HasIndex(x => x.LocationCultivationId);
        sm.HasIndex(x => x.IsHealthy);
        sm.HasIndex(x => x.LastReadingUtc);

        // ===== SafetyRule =====
        var sr = model.Entity<SafetyRule>();
        sr.ToTable("safety_rules");
        sr.HasKey(x => x.RuleId);
        sr.HasIndex(x => x.Domain);
        sr.HasIndex(x => x.IsActive);
        sr.HasIndex(x => x.Severity);
        sr.Property(x => x.ConditionsJson).HasColumnType("TEXT");

        // ===== Greenhouse / Cultivation (DEC-006: row = cultivation) =====
        var gh = model.Entity<Greenhouse>();
        gh.ToTable("greenhouses");
        gh.HasKey(x => x.Id);

        var cu = model.Entity<Cultivation>();
        cu.ToTable("cultivations");
        cu.HasKey(x => x.Id);
        cu.HasIndex(x => x.GreenhouseId);
        cu.HasIndex(x => x.CropId);

        // ===== Crop catalog (static reference data, seeded via migration) =====
        var crop = model.Entity<Crop>();
        crop.ToTable("crops");
        crop.HasKey(x => x.Id);
        crop.HasIndex(x => x.Category);
        crop.HasData(CropCatalog.All);

        // ===== Harvests (yield ground truth) =====
        var harvest = model.Entity<Harvest>();
        harvest.ToTable("harvests");
        harvest.HasKey(x => x.Id);
        harvest.HasIndex(x => x.CultivationId);

        // ===== Cultivation images =====
        var img = model.Entity<CultivationImage>();
        img.ToTable("cultivation_images");
        img.HasKey(x => x.Id);
        img.HasIndex(x => x.CultivationId);

        // ===== Observations / interventions =====
        var obs = model.Entity<Observation>();
        obs.ToTable("observations");
        obs.HasKey(x => x.Id);
        obs.HasIndex(x => x.CultivationId);
        obs.Property(x => x.DetailsJson).HasColumnType("TEXT");
    }
}
