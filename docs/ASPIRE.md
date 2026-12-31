# Local Aspire stack

BIOT-011 starts at `d499e531a2d410eee05a2ddb62c8f5fd3e3ce4ec` on the stacked M3 branch. This is a development host for the API, database, website and authenticated broker. The smoke harness dispatches a test job to a simulated peer and exercises the [job API](OPERATOR-API.md#job-execution--biot-020) against a separate simulator. It passes ephemeral reader and operator tokens through the secret monitor-reader and job-operator parameters. The test clock advances four times faster for the plant and regulator while MQTT timestamps use real UTC. The harness covers two-stage completion, an independent draft edit, pause, resume, file checkpoint restart, cancellation, simulated sensor failure and reset. All device I/O is virtual.

## Start

Use the pinned .NET SDK, Aspire CLI 17.0.2 with its dashboard and orchestration bundle, and a running Docker engine. Build the server filter first. From the checkout root run

```sh
dotnet build BrewIoT.Server.slnf
cd server/BrewIoT.Server.AppHost
aspire run
```

Open the authenticated dashboard link printed by the host. Keep that link and diagnostic exports private. Aspire may ask about local development certificate trust. The smoke test below uses the HTTP loopback profile for Aspire and service diagnostics, with mutual TLS for MQTT. It does not install a trust root.

| Resource | Development behavior |
|---|---|
| BrewDb | SQLite defaults to the OS local application data folder under `BrewIoT/development/brewiot.db`. Override the directory with `Database__Directory`. The API owns migrations. |
| mosquitto | Eclipse Mosquitto 2.1.4 pinned by image digest. Aspire assigns a local MQTT TLS port. Only the API receives the broker endpoint and client identity. |
| apiservice | Waits for the broker resource to start. Readiness requires the recipe table to be queryable and an authenticated MQTT session when configured. |
| webfrontend | Starts after API readiness. Checks API liveness through the shared operator client so the site can still show data during a broker outage. |

For the optional PostgreSQL profile follow [database setup](DATABASE.md). Set `Database__Provider=Postgres` and supply `ConnectionStrings__BrewDb` through protected AppHost configuration. This references an existing PostgreSQL service. Switching providers does not copy data. Configure application role tokens separately as described in [the operator API](OPERATOR-API.md). The [sample recipe workspace](../README.md#try-the-local-recipe-workspace) continues to use its own temporary database.

## Broker identity and recovery

AppHost generates a throwaway CA and separate server and client certificates. Only the broker directory is mounted into the container, read-only. The CA signing key is discarded after issuance. Normal shutdown removes the temporary directory. Restart AppHost after a week to refresh development certificates. A full restart also discards broker state. Do not reuse these identities or this nonpersistent broker for deployment.

The API uses MQTTnet 5.2.0.1603 with MQTT 3.1.1, a clean session, custom CA trust, hostname verification and a client certificate. The broker requires a verified identity and limits the API to its v1 directions. There is no anonymous listener. See [MQTT v1](MQTT.md) for optional development device identities. The API reconnect loop has a five-second connection timeout and jittered delays capped at 30 seconds. No broker configuration is required for standalone API tests. For a standalone broker connection provide both settings through protected configuration.

| Environment key | Example value |
|---|---|
| Broker__Endpoint | `mqtts://broker.example.invalid:8883` |
| Broker__Certificates | `/protected/api-identity` containing ca.pem, cert.pem and key.pem |

## Verify

With this checkout's AppHost stopped, run `python3 scripts/smoke-aspire.py` from the repository root. Set `ASPIRE_CLI` to the Aspire executable if it is outside PATH. The script uses temporary SQLite, checks client certificate rejection, stops and starts its own broker and API in turn, then checks dashboard logs and traces. The host and its resources stop on exit. Ports 15171, 19237, 20034, 5267 and 5249 must be available.

Development-only `/alive` tests the process and `/health` reports readiness. Expect HTTP 503 on the API when MQTT is disconnected and on the website during API outages. Both recover without restarting the dependent process. To check metrics, load the Recipes page, then select Metrics in the dashboard and inspect `http.server.request.duration` for both services. Metrics are separate from the CLI log and trace export.

The [BIOT-012 smoke checks](MQTT.md#verification) also exercise device-specific ACLs, Last Will and heartbeat recovery. The [BIOT-013 checks](DISPATCH.md) exercise outbox delivery and persisted reports.

See [monitoring](MONITORING.md) for MQTT logs, traces and metrics in Aspire.
