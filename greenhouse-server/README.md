# greenhouse-server

The central server for SSGreenhouse: the **memory and brain** side of the
edge/server split (see `../project.md` → DEC-004 and `../architecture.md`).

It stores the Digital Twin in SQL and serves history over REST. It never holds
the greenhouse's reflexes — the control loop and Safety Guardian live on the edge
(`../greenhouse-edge`) so the greenhouse keeps running safely even when this
server or the network is down.

- **.NET 10** (net10.0), ASP.NET Core Minimal API
- **EF Core + SQLite** (swap the provider for Postgres/SQL Server later — one line)
- **OpenAPI** document at `/openapi/v1.json`

## Run it

```bash
cd src/SSGreenhouse.Server
dotnet run
# or from the solution root:
dotnet run --project src/SSGreenhouse.Server
```

Creates `twin.db` (SQLite) on first run. Default dev URL is printed on startup
(e.g. http://localhost:5xxx); pass `--urls http://localhost:5080` to fix it.

## Endpoints

| Method | Route                              | Purpose                                  |
|--------|------------------------------------|------------------------------------------|
| GET    | `/health`                          | Liveness check                           |
| POST   | `/api/telemetry/events`            | Edge → server ingest (batch of events)   |
| GET    | `/api/cultivations/{id}/events`    | History (`?type=`, `?limit=1..1000`)     |
| GET    | `/api/cultivations/{id}/summary`   | At-a-glance state for one cultivation    |
| GET    | `/openapi/v1.json`                 | OpenAPI document                         |

### Try it

```bash
curl -X POST http://localhost:5080/api/telemetry/events \
  -H "Content-Type: application/json" \
  -d '[{"ts":"2026-07-01T06:05:00","cultivationId":"cult-001","type":"reading","payload":{"sensor":"soil_moisture","value":41.3,"unit":"%","quality":"ok"}}]'

curl http://localhost:5080/api/cultivations/cult-001/summary
```

## Data model

One table, `events` — an append-only log that mirrors the edge's Digital Twin
schema (`../greenhouse-edge/greenhouse/twin/events.py`). No UPDATE, no DELETE.
The `payload` column is opaque JSON, so new event types need no schema change.

## Layout

```
src/SSGreenhouse.Server/
  Program.cs                wires EF, OpenAPI, endpoints; EnsureCreated on startup
  appsettings.json          ConnectionStrings:Twin
  Domain/TwinEvent.cs       the append-only event entity
  Data/TwinDbContext.cs     EF Core context + indexes
  Contracts/Dtos.cs         ingest DTO + response shapes
  Endpoints/
    TelemetryEndpoints.cs   POST ingest (edge → server)
    CultivationEndpoints.cs GET history + summary
```

## Known issues / deferred

- **Schema creation** uses `EnsureCreated()` for the skeleton. Switch to EF Core
  migrations before running against any database you care about keeping.
- **Security (NU1903):** `Microsoft.AspNetCore.OpenApi` 10.0.9 transitively pulls
  `Microsoft.OpenApi` 2.0.0, which has advisory GHSA-v5pm-xwqc-g5wc (High). The
  patched line (3.x) breaks the 10.0.9 source generator, so it is not yet
  upgradable. We only *generate* an OpenAPI doc (never parse untrusted input), so
  exploitability here is negligible. Resolve when a .NET 10 servicing release
  bumps it, or drop the OpenAPI package for a clean scan. The SQLite native lib
  advisory (GHSA-2m69-gcr7-jv3q) is already fixed by pinning
  `SQLitePCLRaw.bundle_e_sqlite3` 3.0.3.

## Next slices

1. **MQTT ingest** — add a subscriber that funnels edge telemetry into the same
   persistence path (telemetry up over MQTT; this REST endpoint stays for tests
   and manual pushes).
2. **Commands / config down** — endpoints or MQTT topics for the server to send
   goals/setpoints to the edge (the edge still owns final safety authority).
3. **Mobile backend** — the REST API here is the surface a mobile app consumes.
