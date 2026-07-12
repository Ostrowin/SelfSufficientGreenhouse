using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using SSGreenhouse.Server.Contracts;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// Schema contract test — the server half of the golden-file guard.
///
/// docs/twin-schema.examples.json holds one golden wire event per contract type.
/// The edge pins the same file from the other side (greenhouse-edge/tests/
/// test_contract.py proves its factories produce exactly these shapes). Here we
/// prove the server (a) deserializes them into the ingest DTO without loss and
/// (b) accepts and round-trips them through the REAL pipeline — so the two
/// codebases cannot drift apart silently again (it happened once:
/// sensor_reading/sensorId vs reading/sensor).
/// </summary>
public class SchemaContractTests : IClassFixture<DashboardFactory>
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly string[] ContractTypes =
        ["cultivation_started", "reading", "decision", "command", "command_result", "safety_event"];

    private readonly DashboardFactory _factory;

    public SchemaContractTests(DashboardFactory factory) => _factory = factory;

    /// <summary>Walk up from the test output folder to the repo root's golden file.</summary>
    private static string FindGoldenPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "twin-schema.examples.json");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate docs/twin-schema.examples.json above the test directory.");
    }

    private static JsonElement LoadGoldenEvents()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FindGoldenPath()));
        return doc.RootElement.GetProperty("events").Clone();
    }

    [Fact]
    public void Golden_covers_every_contract_event_type_exactly_once()
    {
        var types = LoadGoldenEvents().EnumerateArray()
            .Select(e => e.GetProperty("type").GetString())
            .ToList();

        Assert.Equal(ContractTypes.Order(), types.Order());
    }

    [Fact]
    public void Golden_events_deserialize_into_the_ingest_dto_without_loss()
    {
        foreach (var golden in LoadGoldenEvents().EnumerateArray())
        {
            // Exactly the contract envelope — nothing more, nothing less.
            var keys = golden.EnumerateObject().Select(p => p.Name).Order().ToArray();
            Assert.Equal(new[] { "cultivationId", "payload", "ts", "type" }, keys);

            // The same deserialization defaults the ASP.NET pipeline uses (camelCase).
            var dto = golden.Deserialize<EventDto>(Web);
            Assert.NotNull(dto);
            Assert.Equal(golden.GetProperty("ts").GetString(), dto!.Ts);
            Assert.Equal(golden.GetProperty("cultivationId").GetString(), dto.CultivationId);
            Assert.Equal(golden.GetProperty("type").GetString(), dto.Type);
            Assert.Equal(JsonValueKind.Object, dto.Payload.ValueKind);
            Assert.True(JsonElement.DeepEquals(golden.GetProperty("payload"), dto.Payload),
                "payload must survive DTO deserialization byte-for-byte");
        }
    }

    [Fact]
    public async Task Golden_events_pass_the_real_ingest_pipeline_and_round_trip()
    {
        var golden = LoadGoldenEvents();
        var client = _factory.CreateClient();

        // POST the golden batch through the real endpoint (validation + Guardian).
        var response = await client.PostAsync(
            "/api/telemetry/events",
            new StringContent(golden.GetRawText(), Encoding.UTF8, "application/json"));
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(golden.GetArrayLength(), result.GetProperty("accepted").GetInt32());
        Assert.Equal(0, result.GetProperty("vetoed").GetInt32());
        Assert.Equal(0, result.GetProperty("errors").GetArrayLength());

        // Read back and verify nothing was lost or mangled in storage.
        var stored = await client.GetFromJsonAsync<JsonElement>(
            "/api/cultivations/cult-golden/events?limit=100");
        Assert.Equal(golden.GetArrayLength(), stored.GetArrayLength());

        foreach (var expected in golden.EnumerateArray())
        {
            var match = stored.EnumerateArray().SingleOrDefault(s =>
                s.GetProperty("ts").GetString() == expected.GetProperty("ts").GetString()
                && s.GetProperty("type").GetString() == expected.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.Object, match.ValueKind);

            // Every original payload key survives verbatim. Commands additionally gain
            // the server's "_verdict" annotation, so this is a superset check.
            var storedPayload = match.GetProperty("payload");
            foreach (var prop in expected.GetProperty("payload").EnumerateObject())
            {
                Assert.True(storedPayload.TryGetProperty(prop.Name, out var storedValue),
                    $"stored {expected.GetProperty("type")} payload lost key '{prop.Name}'");
                Assert.True(JsonElement.DeepEquals(prop.Value, storedValue),
                    $"stored {expected.GetProperty("type")} payload mangled key '{prop.Name}'");
            }
        }
    }
}
