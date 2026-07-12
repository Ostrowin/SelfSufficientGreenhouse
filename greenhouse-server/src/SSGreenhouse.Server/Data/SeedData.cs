using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Data;

/// <summary>
/// Seeds the database with test data on startup (Development only).
/// </summary>
public static class SeedData
{
    public static async Task SeedAsync(TwinDbContext db)
    {
        // Only seed if empty
        if (db.Events.Any())
            return;

        var now = DateTimeOffset.UtcNow;
        var cultivationId = "test-greenhouse-01";

        // 0. Spatial model (DEC-006): a greenhouse with one row = one cultivation,
        //    pinned to the seeded profile.
        db.Greenhouses.Add(new Greenhouse
        {
            Id = "gh-01",
            Name = "Szklarnia 1",
            CreatedAtUtc = now
        });
        db.Cultivations.Add(new Cultivation
        {
            Id = cultivationId,
            GreenhouseId = "gh-01",
            Name = "Rządek 1 — pomidor",
            Crop = "tomato",
            RowIndex = 1,
            PinnedProfileId = "tomato-heirloom-v1",
            PinnedProfileVersion = 1,
            CreatedAtUtc = now
        });

        // 1. Create a crop profile
        var cropProfile = new CropProfile
        {
            Id = "tomato-heirloom-v1",
            Name = "Tomato (Heirloom)",
            Crop = "tomato",
            OptimizationGoal = "yield",
            Version = 1,
            IsActive = true,
            CreatedAtUtc = now,
            EnvironmentalTargetsJson = """{"tempMin":18,"tempMax":26,"humidityMin":60,"humidityMax":80,"co2Min":400,"co2Max":1000}"""
        };
        db.CropProfiles.Add(cropProfile);

        // 2. Register sensors
        var sensors = new[]
        {
            new SensorMetadata
            {
                SensorId = "temp-01",
                Name = "Main Climate Sensor",
                SensorType = "temperature",
                LocationCultivationId = cultivationId,
                Unit = "°C",
                MinRange = -10,
                MaxRange = 60,
                RegisteredAtUtc = now,
                IsHealthy = true,
                LastReadingUtc = now
            },
            new SensorMetadata
            {
                SensorId = "humidity-01",
                Name = "Climate Humidity Sensor",
                SensorType = "humidity",
                LocationCultivationId = cultivationId,
                Unit = "%RH",
                MinRange = 0,
                MaxRange = 100,
                RegisteredAtUtc = now,
                IsHealthy = true,
                LastReadingUtc = now
            },
            new SensorMetadata
            {
                SensorId = "co2-01",
                Name = "CO2 Sensor",
                SensorType = "co2",
                LocationCultivationId = cultivationId,
                Unit = "ppm",
                MinRange = 0,
                MaxRange = 5000,
                RegisteredAtUtc = now,
                IsHealthy = true,
                LastReadingUtc = now
            }
        };
        db.SensorMetadata.AddRange(sensors);

        // 3. Create a safety rule
        var safetyRule = new SafetyRule
        {
            RuleId = "overheat-protect",
            Name = "Overheat Protection",
            RuleType = "hard_bound",
            Domain = "climate",
            Description = "Prevent greenhouse temp from exceeding 30°C",
            ConditionsJson = """{"maxTemp":30}""",
            ViolationAction = "veto",
            Severity = "critical",
            IsActive = true,
            CreatedAtUtc = now
        };
        db.SafetyRules.Add(safetyRule);

        // 4. Add reading events — contract shape (docs/twin-schema.md): type "reading",
        //    payload.sensor = metric name from the registry, canonical units, quality tag.
        var events = new List<TwinEvent>();
        for (int i = 0; i < 5; i++)
        {
            var eventTime = now.AddMinutes(-i * 10);

            events.Add(new TwinEvent
            {
                Ts = eventTime.ToString("O"),
                CultivationId = cultivationId,
                Type = "reading",
                Payload = $$"""{"sensor":"air_temperature","value":{{20 + i}},"unit":"C","quality":"ok"}""",
                ReceivedAtUtc = eventTime
            });

            events.Add(new TwinEvent
            {
                Ts = eventTime.ToString("O"),
                CultivationId = cultivationId,
                Type = "reading",
                Payload = $$"""{"sensor":"air_humidity","value":{{65 + (i % 3)}},"unit":"%","quality":"ok"}""",
                ReceivedAtUtc = eventTime
            });
        }

        db.Events.AddRange(events);
        await db.SaveChangesAsync();
    }
}
