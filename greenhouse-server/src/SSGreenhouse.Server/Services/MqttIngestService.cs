using System.Text.Json;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Extensions.ManagedClient;
using MQTTnet.Protocol;
using SSGreenhouse.Server.Contracts;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// MQTT adapter for telemetry ingest — subscribes to the edge's topic and
/// funnels every batch into the same <see cref="TelemetryIngestService"/> the
/// REST endpoint uses. One ingest path, two transports (DEC-004: telemetry up
/// over MQTT, tolerant of intermittent connectivity).
///
/// Off by default (<c>Mqtt:Enabled=false</c>) — turning it on needs a broker
/// (e.g. a local Mosquitto). The managed client auto-reconnects, and the
/// persistent session (CleanSession=false + fixed ClientId) makes the broker
/// queue QoS-1 messages while this server is down.
/// </summary>
public class MqttIngestService(
    IServiceProvider services,
    IConfiguration config,
    ILogger<MqttIngestService> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue<bool>("Mqtt:Enabled"))
        {
            logger.LogInformation("MQTT ingest disabled (Mqtt:Enabled=false)");
            return;
        }

        var host = config["Mqtt:Host"] ?? "localhost";
        var port = config.GetValue("Mqtt:Port", 1883);
        var topic = config["Mqtt:Topic"] ?? "greenhouse/events";
        var clientId = config["Mqtt:ClientId"] ?? "ssgh-server";

        using var client = new MqttFactory().CreateManagedMqttClient();
        client.ApplicationMessageReceivedAsync += e => HandleMessageAsync(e);

        var options = new ManagedMqttClientOptionsBuilder()
            .WithAutoReconnectDelay(TimeSpan.FromSeconds(5))
            .WithClientOptions(new MqttClientOptionsBuilder()
                .WithTcpServer(host, port)
                .WithClientId(clientId)
                .WithCleanSession(false)   // broker queues QoS-1 messages while we are down
                .Build())
            .Build();

        await client.StartAsync(options);
        await client.SubscribeAsync(
            [new MqttTopicFilterBuilder().WithTopic(topic)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build()]);
        logger.LogInformation("MQTT ingest listening on {Host}:{Port} topic '{Topic}'", host, port, topic);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) { /* shutting down */ }
        await client.StopAsync();
    }

    private async Task HandleMessageAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        try
        {
            var json = e.ApplicationMessage.ConvertPayloadToString();
            var events = JsonSerializer.Deserialize<EventDto[]>(json, Web);
            if (events is null || events.Length == 0)
                return;

            // BackgroundService has no request scope — make one per message,
            // exactly like one HTTP request.
            using var scope = services.CreateScope();
            var ingest = scope.ServiceProvider.GetRequiredService<TelemetryIngestService>();
            var result = await ingest.IngestAsync(events);
            logger.LogDebug("MQTT batch: {Accepted} accepted, {Vetoed} vetoed", result.Accepted, result.Vetoed);
        }
        catch (Exception ex)
        {
            // A poison message must not kill the subscriber.
            logger.LogError(ex, "Failed to process an MQTT telemetry message");
        }
    }
}
