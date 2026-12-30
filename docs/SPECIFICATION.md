# BrewIoT v1 — completion specification

**Status:** Revised specification — confirmed direction (revision 2)  
**Baseline:** [BrewIoT main, bd80ccf](https://github.com/bijington/BrewIoT/tree/bd80ccfde86df566ac7ba9cae3e54e62f4745123)  
**Date:** 30 December 2026

## 1. Objective and confirmed scope

BrewIoT is a local-first .NET home-brewing platform. The home server and Aspire dashboard run on a Raspberry Pi, while a second Raspberry Pi autonomously controls fermentation, conditioning and cold crash. Meadow is the next device platform, sharing the execution core and MQTT contract.

| Decision | Confirmed direction |
|---|---|
| Initial automation | Fermentation and conditioning (including cold crash); no hot-side automation. |
| Controller | Raspberry Pi first; Meadow follows after the Pi is proven. |
| Network loss | Configurable per device: continue or pause, with locally enforced timeouts. |
| Full recipe | Design the complete beer-recipe data model now; implement only temperature-control workflows initially. |
| Clients | Web and MAUI have full functional parity for currently supported workflows. |
| Existing code | Reuse only what serves these goals; refactor, replace or remove obsolete code. |
| Storage | SQLite default; PostgreSQL-ready EF Core boundary and provider test coverage. |

P0 (Pi-first release): local deployment; exact full recipe schema and persistence; basic recipe metadata and fermentation-profile authoring; versioned profiles, batches and controller jobs; MQTT; configurable offline policies; live status, history and client parity; safe Pi hardware operation. Full non-control fields are optional and may be round-tripped via the API, but rich ingredient/mash/boil/packaging editing and recipe calculations are subsequent milestones. Both clients gain new operator features together. A temperature-profile-only recipe is valid. Meadow is P1, not a blocker for the Pi release.

Out of scope: automated hot-side brewing, pumps/valves, inventory, BeerXML/BeerJSON, automatic firmware updates, Internet-facing services, cloud dependency and multi-zone device control. The system supports multiple registered devices, at most one pending/active job per device.

## 2. Repository review

Static review of the repository file tree and selected source files at the baseline commit. No build, runtime test or connected hardware test was performed.

| Existing area | Finding | Required change |
|---|---|---|
| `server/BrewIot.Server.AppHost` | Aspire 9.5.2 on .NET 9 connects the API, Razor Pages web app and SQLite resource. AppHost calls the DB resource `my-database` while API requests connection name `brewdb`. WaitFor calls are commented out. | Align resource names and dependencies, add broker and deployable dashboard. Upgrade supported packages. |
| `server/BrewIot.Server.Web` | Razor Pages for devices/recipes and an HTTP API client already exist. | Keep Razor Pages, finish recipe editor and add live dashboard/jobs/history. Avoid a rewrite. |
| `server/BrewIot.Server.ApiService` | DeviceController has CRUD and readings endpoints. RecipeController GET/POST stores name/version but not the steps. JobController creates a device-only job; it does not create stages or a recipe snapshot, and its existing-job check risks blocking subsequent runs. | Complete contracts, validation, jobs and MQTT orchestration. |
| `server/BrewIot.Server.Data` | EF Core SQLite, BrewContext, migrations, Device, DeviceReading, Recipe, RecipeStep, Job, JobStage already exist. RecipeStep entity only defines name/id, unlike shared contract. | Extend schema with durable versioned profiles, stage parameters, timestamps, state/events. |
| `shared/BrewIoT.Shared.Models/Device.cs` | Shared RecipeStep has target temperature and duration; DeviceType only has Unknown and Meadow. Several shared models live in one file. | Preserve compat where practical, separate DTOs, add RaspberryPi, versioned MQTT contracts and explicit units/order. |
| `device/BrewIoT.Device.Api` | HTTP client created per call; stage route has hardcoded ID, and its routes do not match the current server routes; readings posted separately. | Replace controller network path with MQTT; preserve HTTP between UI and server. |
| `device/BrewIoT.Device.Meadow` | Meadow SDK, F7FeatherV2, netstandard2.1. JobController sets hard-coded Cold crash at 2°C; API polling and reading reports are commented out. TemperatureController has PID, LM35 ambient, MAX31865/PT100 liquid sensing and inverted PWM outputs. Run uses sequential reads/writes and a delay. | Remove static/hardcoded job state, extract execution and control logic, review outputs and fault handling, add MQTT. |
| `device/BrewIoT.Device.Pi` | .NET 9 host with GPIO and Iot.Device.Bindings. MAX31865 construction/actual temperature reading and relay control are commented out. | Complete hardware adapters and reuse runtime. |
| Repository hygiene | Case-variant server folders, legacy _ApiService, tracked empty recipe database, no visible test or deployment projects. | Canonicalise paths with case-sensitive Linux CI; remove obsolete code after confirming references; ignore generated databases; add tests and deployment manifests. |

### Refactoring principle

Existing structure is a resource, not a compatibility obligation. Retain useful sensor/PID code, proven UI and data, but replace static job controllers, polling, duplicate contracts, legacy API projects and unused scaffolding where simplification helps. Razor Pages and MAUI are reasonable starting points; redesign where justified. Remove obsolete references and build paths with CI verification. Preserve usable data via documented migration/export and obtain approval before destructive resets. No need to retain unused internal device HTTP endpoints after MQTT cutover; both actual clients use a single versioned API.

## 3. Target architecture

```mermaid
flowchart LR
    U[Browser] -->|HTTPS| W[Web application]
    N[MAUI client] -->|HTTPS / SignalR| A
    subgraph Home[Home server Raspberry Pi - ARM64]
      W -->|HTTP internal| A[ASP.NET Core API]
      A --> DB[(EF Core - SQLite or PostgreSQL)]
      A <-->|MQTT| B[Mosquitto]
      W -->|OTLP| D[Aspire dashboard]
      A -->|OTLP| D
    end
    subgraph Controller[Separate Raspberry Pi - Meadow later]
      M[MQTT adapter] <--> E[Recipe executor]
      E --> C[Local temperature regulator]
      C <--> H[Hardware adapters - sensors and outputs]
      E <--> S[(Local job checkpoint)]
    end
    B <-->|MQTT over LAN / TLS| M
    A -->|SignalR notifications| U
```

The API is the system of record for recipe definitions, revisions, device registration, job requests, audit and recorded observations. A controller is authoritative for actual physical outputs, active job progress and safety. MQTT is a transport, not a database; the broker is not responsible for scheduling or safety. A job contains a complete immutable executable fermentation-profile snapshot and IDs for the full recipe version and batch; no ingredients or manual mash/boil instructions are sent. It is not fetched stage by stage.

Keep application logic independent of transport, UI and database provider; both clients use shared DTOs and the same versioned HTTP/SignalR contract. Introduce a library such as BrewIoT.Device.Core containing platform-neutral recipe execution, safety logic and temperature control interfaces; target netstandard2.1 or the demonstrated common subset of the actual Meadow and Pi runtimes. Keep device transport abstractions small (e.g. IDeviceTransport), with a supported MQTT client per platform if the same library/version cannot run on both. Avoid requiring ASP.NET Core, EF Core or a large host dependency on Meadow. Create sensor, actuator, clock, state-store, and temperature-regulator interfaces so tests do not depend on hardware.

## 4. Server deployment (P0)

- Reference platform: Raspberry Pi 4 or 5 running 64-bit Raspberry Pi OS, preferably 4 GB+ RAM and persistent SSD storage.
- First modernise server/Pi to .NET 11 STS with compatible stable Aspire/EF packages (latest stable requested after M0); pin SDK/package versions. Do not retarget Meadow blindly: validate its firmware, SDK, package and serialization compatibility separately.
- Use Aspire AppHost for development orchestration; model API, web, SQLite and Mosquitto. For production publish ARM64 images and Compose via the supported Aspire Docker integration (or a checked-in Compose deployment if SQLite integration needs explicit handling).
- Compose services: web, API, Mosquitto, Aspire dashboard, HTTPS reverse proxy as needed; optional PostgreSQL profile. No requirement to run the development AppHost/SDK on the production Pi. Standalone dashboard receives OTLP logs, metrics and traces; resource orchestration views may differ from AppHost mode.
- Use persistent data mounts for SQLite, broker configuration/persistence and secrets as appropriate. DB migration is owned by API only; ensure startup readiness, health checks, restart policy, and no database inside a disposable container.
- Use a DHCP reservation/local DNS name such as brew.local (illustrative only). Expose web UI and authenticated API/SignalR over HTTPS via a LAN reverse proxy so MAUI can connect, keeping internal container and OTLP endpoints private; expose authenticated MQTT/TLS on the LAN to controllers only. Restrict/authenticate Aspire dashboard.
- Configuration through environment variables and protected secret files; no credentials in source or images. Include documented bootstrap, upgrade, backup, restore, rollback and reboot procedures. Apply migrations safely with a pre-upgrade backup, and confirm backup restoration.
- Deliver server images and compose configuration with predictable version tags; check that all images actually support linux/arm64. Provide example configuration files with fake credentials.

Acceptance: starting from a clean supported Pi, follow README to deploy; website and dashboard accessible; API/broker healthy; reboot restores services and historical data. Dashboard shows real API/web logs and traces. Back up and restore a test recipe/job to a clean instance.

### Database portability (P0 architecture)

- Use one provider-neutral domain model and DbContext; place EF Core configuration and provider selection in the server persistence composition root (e.g. AddBrewPersistence). Neither clients nor controller reference EF entities, connection strings or provider APIs. Keep business logic outside data access.
- Configuration: Database:Provider = Sqlite (default) or Postgres; ConnectionStrings:BrewDb supplies the appropriate connection string. SQLite file sits on a persistent mount. Postgres is an optional Compose service or external instance. Fail fast on invalid configuration.
- Use Microsoft.EntityFrameworkCore.Sqlite and Npgsql.EntityFrameworkCore.PostgreSQL with compatible EF versions. Separate migration sets and model snapshots per provider; every shared model change must migrate and test both. API/migration runner alone owns schema changes.
- Use provider-neutral LINQ and explicit constraints/transactions. Avoid SQLite-specific SQL, rowid, implicit type conversions, database-specific JSON queries and assumptions about date, decimal, collation and case semantics. Isolate any provider-specific optimisation and test equivalent behaviour. Use application-generated concurrency tokens. Normalise search keys. Test precision and UTC mapping.
- Enforce one active job through a unique device lease in the database, not SQLite single-writer behaviour or an in-process lock. Test transactional job/outbox and concurrent starts on both providers.
- Run identical integration suites on real SQLite (file) and ephemeral PostgreSQL, including empty/upgrade migrations, recipe/ingredients round trip, constraints, concurrency, history queries, timestamps and backup/restore.
- A clean installation switches provider via configuration and migration. An existing database requires data transfer as well: plan maintenance window with no active/uncertain jobs, consistent backup, create target schema, import in referential order with preserved IDs/timestamps, verify counts/references/domain invariants, test both clients and cut over. Keep original read-only for rollback, no dual-write. A verified transfer tool/dry-run is required before any production migration; not needed for initial SQLite operation.
- Acceptance: both providers pass shared migrations and API/job tests; SQLite operates by default without PostgreSQL installed.

## 5. Device provisioning and controller builds (P0 Pi; P1 Meadow)

- Stable unique device identifier stored locally, provisioned against a registered server device; human-readable display name independent. DeviceType includes Meadow, RaspberryPi and Simulator.
- Configuration: broker endpoint, identity/credentials, supported temperature bounds, sensor mapping, allowed actuators (heat/cool), calibration, control timing, watchdog settings and suitable minimum on/off constraints. Hardware-specific limits cannot be overridden by recipe. Add locally persisted versioned network-loss settings (section 6).
- At boot outputs stay in their verified safe state pending configuration, valid sensors, self-test and explicit start/resume authorisation.
- Pi: publish platform-appropriate ARM64 executable, run as a dedicated restricted systemd service, grant only required GPIO/SPI access. Supply configuration and service installation/upgrade instructions.
- Meadow (P1): deliver compatible firmware/app package for the current F7 board and local deployment instructions. Early spike: use Meadow-compatible MQTT, TLS certificate verification, serialization, reconnect and flash checkpointing; measure memory under realistic message rates. Prefer small payloads and bounded buffers.
- Share execution policy, validation and tests; allow different hardware adapters. Provide a desktop controller simulator with simulated temperature dynamics and outputs, configurable rate, and injected network/sensor failures. Simulation must not activate physical outputs.
- Local display (optional Pi display, existing Meadow display in P1) shows job name, stage, measured/target temperature, connectivity and fault state; physical stop must not depend on the website.

Acceptance P0: Pi and simulator identify, report readings, accept a valid profile and pass replay/fault tests. P1: Meadow passes equivalent tests with the same contract. Actual actuator validation on appropriate hardware is required before use.

## 6. Recipe and job requirements (P0)

### Exact beer-recipe domain model

A recipe is a reusable definition; a recipe version contains a snapshot of the planned beer; a brew batch is an actual brew associated with a published version; a job is an executable fermentation or conditioning activity on a device. The following target schema covers a full beer recipe without requiring all non-control UX features in P0.

**Conventions:** IDs are application-generated UUIDs (legacy IDs explicitly mapped); required unless marked “?”. All foreign keys and parent indexes explicit. Integer seconds, canonical metric units, finite decimal quantities with defined precision; use portable scaled integers for quantities requiring exact DB round-trip/comparison (e.g. grams, millilitres, milli-degrees Celsius). Gravity uses specific-gravity decimal (e.g. 1.050); store UTC instants consistently. Enums stable codes, not display labels. Validation enforces non-negative quantities and sensible bounds; temperatures additionally constrained by device capabilities. Child collections explicitly ordered.

| Entity | Fields (minimum; ? = nullable) |
|---|---|
| Recipe | id PK, name, description?, createdUtc, updatedUtc, archivedUtc? |
| RecipeVersion | id PK, recipeId FK, revisionNumber, status (Draft, Published), name, description?, recipeType? (AllGrain, Extract, PartialMash), styleName?, styleGuide?, styleCode?, author?, notes?, createdUtc, publishedUtc?, batchVolumeMl?, boilVolumeMl?, boilDurationSeconds?, mashEfficiencyPercent?, brewhouseEfficiencyPercent?, targetOriginalGravity?, targetFinalGravity?, targetAbvPercent?, targetIbu?, targetColourEbc?, carbonationVolumesCo2?, targetMashPh?, concurrencyToken |
| RecipeIngredient | id PK, recipeVersionId FK, order, category (Fermentable, Hop, Yeast, Water, Salt, Other), name, supplier?, productCode?, additionStage (Mash, Sparge, Boil, Whirlpool, Fermentation, Conditioning, Packaging, Other), additionTimingSeconds?, timingReference? (BeforeEnd, AfterStart, ContactDuration), processStepId? FK, fermentationStepId? FK, notes? |
| FermentableDetail | ingredientId PK/FK, massGrams, type (Grain, Extract, Sugar, Adjunct, Other), colourEbc?, extractPotentialPercent? |
| HopDetail | ingredientId PK/FK, massGrams, form? (Pellet, Whole, Extract), alphaAcidPercent?, dryHopContactSeconds? |
| YeastDetail | ingredientId PK/FK, strain?, manufacturer?, form? (Dry, Liquid, Slurry, Other), quantity, quantityUnit (Gram, Millilitre, Package, CellCount), attenuationPercent?, recommendedMinC?, recommendedMaxC?, pitchTemperatureC? |
| WaterDetail | ingredientId PK/FK, volumeMl, sourceName?, calciumMgPerL?, magnesiumMgPerL?, sodiumMgPerL?, chlorideMgPerL?, sulfateMgPerL?, bicarbonateMgPerL?, pH? |
| OtherIngredientDetail | ingredientId PK/FK, quantity, unit (Gram, Millilitre, Item), purpose?; used for Salt/Other |
| RecipeProcessStep | id PK, recipeVersionId FK, order, phase (Mash, Sparge, Boil, Whirlpool, Chill, Packaging, Other), name, instructions?, targetC?, durationSeconds?, volumeMl? — manual reference ONLY |
| PackagingPlan | recipeVersionId PK/FK, method (Bottle, Keg, Other), packagedVolumeMl?, targetCarbonationVolumesCo2?, primingIngredientId? FK, conditioningTemperatureC?, conditioningDurationSeconds?, notes? — manual reference only |
| TargetWaterProfile | recipeVersionId PK/FK, calciumMgPerL?, magnesiumMgPerL?, sodiumMgPerL?, chlorideMgPerL?, sulfateMgPerL?, bicarbonateMgPerL?, notes? |
| FermentationProfile | id PK, recipeVersionId FK unique, name, notes? |
| FermentationStep | id PK, profileId FK, order, name, phase (Fermentation, Conditioning, ColdCrash), targetC, durationSeconds, toleranceC, controlMode (Heat, Cool, Auto), timingMode (FromTarget, FromStageStart), stabilisationSeconds, reachTimeoutSeconds? |
| BrewBatch | id PK, recipeVersionId FK, batchName, batchNumber?, status (Planned, InProgress, Completed, Archived), createdUtc, brewedUtc?, actualVolumeMl?, actualOriginalGravity?, actualFinalGravity?, packagedUtc?, notes? |
| BatchMeasurement | id PK, batchId FK, recordedUtc, type (Gravity, pH, Volume, Temperature, Other), value, unit, notes? — manual measurements, distinct from device telemetry |
| Device | id PK, name, platform, capabilities, firmware/protocol version, lastSeenUtc?, archivedUtc? |
| DevicePolicy | id PK, deviceId FK, revisionNumber, lossMode (Continue, Pause), lossTimeoutSeconds, continueMaxOfflineSeconds?, createdUtc, acknowledgedUtc?, concurrencyToken |
| Job | id PK, batchId FK, deviceId FK, recipeVersionId FK, profileId FK, executionSnapshotJson, devicePolicyRevision, requestedState, reportedState, createdUtc, acceptedUtc?, startedUtc?, finishedUtc?, terminalReason?, concurrencyToken |
| JobStage | id PK, jobId FK, order, sourceStepId FK, immutable step snapshot, startedUtc?, completedUtc?, accumulatedHoldSeconds, status |
| ActiveDeviceJob | deviceId PK/FK, jobId FK unique; transactional lease for pending/uncertain/active jobs |
| DeviceReading | id PK, deviceId FK, bootId, sequence, sampledUtc, receivedUtc, liquidC?, ambientC?, targetC?, heatingOutput?, coolingOutput?, jobId?, stageId?, faultFlags |
| JobEvent | id PK, jobId FK, deviceId FK, bootId, eventSequence, eventType, occurredUtc, receivedUtc, payloadJson |
| Command / Outbox | commandId PK, deviceId FK, jobId?, type, payloadJson, createdUtc, expiresUtc, lastAttemptUtc?, attempts, status, acknowledgedUtc?, rejectionReason? |

#### Physical field types and validation rules

The public DTOs use UUID/Guid for IDs, DateTimeOffset UTC for timestamps, nullable equivalents for fields marked ?, integer version/order/duration fields and stable lower-camel-case string enum values. EF mappings use fixed GUID identifiers, UTC timestamp type, boolean flags and bounded text strings. The following defines canonical numeric storage, avoiding floating-point equality and provider-specific decimal comparison:

| Field category | DTO units/type | Storage/validation |
|---|---|---|
| Names / labels | string | 1–200 chars trimmed; optional codes/supplier max 200; notes max 8,000 |
| Identifiers / FK | Guid | non-empty, no provider-generated identity; legacy map |
| Order / revision | int | order starts at 1; unique per parent; revision positive, monotonic |
| Time / duration | UTC instant / long seconds | UTC with explicit offset; non-negative durations, fermentation hold strictly positive; local elapsed monotonic |
| Temperatures / tolerance | decimal Celsius | signed integer milli-Celsius (0.001°C); tolerance positive, validate limits by device; optional sensor values null on fault |
| Mass | decimal grams | signed 64-bit milligrams, 0.001 g precision, positive |
| Volume | long millilitres | positive integer mL, explicit units |
| Generic ingredient quantity | decimal in declared unit | signed 64-bit fixed 0.000001 units; positive, validate unit/category and overflow |
| Gravity | decimal specific gravity | signed 32-bit value × 100,000; positive; no implicit Plato conversion |
| Percentage, pH, IBU, EBC, CO2 volumes, water ion mg/L | decimal in declared unit | signed 64-bit fixed × 1,000; percentages 0–100; pH 0–14; non-negative other values |
| Manual measurement | decimal + explicit unit code | signed 64-bit fixed × 1,000,000; validate allowed unit per measurement type |
| Output duty fraction | decimal 0–1 | integer × 10,000; null if unavailable |
| Boot/event/sample sequence | UUID + long | non-negative monotonic counter per boot; durable event IDs for deduplication |

On input reject values that exceed representable precision/range rather than silently truncate. Use one canonical source for carbonation target (recipe-level field; packaging-level value is optional override). Ingredients linked to a manual step or fermentation step must belong to the same recipe revision and may reference at most one; packaging priming ingredient must belong to that revision. Yeast recommendedMinC <= recommendedMaxC when both present. Published version requires at least a name; execution requires at least one fully valid fermentation step. A draft can be incomplete for editing, but never executable. Optional packaging/water detail records are 0..1 per version. Add child detail FKs and delete only draft children transactionally. Use soft archive for published recipe/batch references. Validate numeric limits as configurable product constraints and restrict actual hardware targets further.

Every ingredient has exactly one matching detail record; Salt/Other share the generic type. Ingredient addition timing is informational, never an automatic action. Validate category/subtype and timing/unit combinations. Optional target metrics are user-declared values, not calculated results. Water ion concentrations describe source water; salts are separate ingredients. Packaging instructions and carbonation targets describe the finished beer. Notes/measurements cover actual outcomes. A separate ingredient catalogue and inventory are not required.

```mermaid
erDiagram
    Recipe ||--o{ RecipeVersion : revisions
    RecipeVersion ||--o{ RecipeIngredient : contains
    RecipeVersion ||--o{ RecipeProcessStep : describes
    RecipeVersion ||--o| PackagingPlan : packages
    RecipeVersion ||--o| TargetWaterProfile : targets
    RecipeVersion ||--o| FermentationProfile : defines
    FermentationProfile ||--o{ FermentationStep : orders
    RecipeVersion ||--o{ BrewBatch : brewed_as
    BrewBatch ||--o{ BatchMeasurement : records
    BrewBatch ||--o{ Job : runs
    Device ||--o{ Job : executes
    Device ||--o{ DevicePolicy : configures
    Job ||--o{ JobStage : snapshots
    Job ||--o{ JobEvent : records
    Device ||--o{ DeviceReading : reports
```

Constraints: unique (recipeId, revisionNumber), (recipeVersionId, order) per ordered collection, (profileId, order), (jobId, order), (deviceId, revisionNumber) for policies, (deviceId, bootId, sequence) for readings and (deviceId, bootId, eventSequence) for events. Published versions and all children immutable; history uses restrictive FKs/soft archive. Job and batch reference same recipe revision; profile belongs to that revision; job policy belongs to chosen device; stage/source step matches job profile. Job/outbox/device lease created in one DB transaction; release only on confirmed terminal state or explicit audited recovery. Batch can contain multiple sequential jobs; job completion does not mean beer packaged. Index reading/job/event queries by IDs and time. Migrate legacy data explicitly; old steps missing target/duration become incomplete drafts, cannot execute. No EF navigation graphs in API. Serialize and test optional complete recipe fields without requiring their UI yet.

### P0 recipe/profile editor and batch selection (both clients)

Create/view/edit/duplicate/archive/publish recipe metadata; add/edit/reorder fermentation stages and preview temperature timeline. Validate device capability, required values, duration, tolerance and timing. Full schema persists now; API can round-trip ingredients and manual mash/boil/packaging information. P0 UI focuses on recipe metadata and temperature profiles, not rich non-control ingredient/process editing or calculations. Updates to profile/metadata preserve all optional non-control fields. New published revision never changes active/historical jobs. Allow creating or selecting batch against published version.

For temperature stages, controlMode = heat, cool or auto subject to hardware capability. timingMode = fromTarget (default) or fromStageStart. FromTarget requires stable in-band temperature for configured stabilisation time, then accumulates hold time only within band. FromStageStart starts timer immediately. Apply configured reach timeout; never bypass safety limits. No temperature ramps required in P0.

Example (illustrative): Pale ale, 20 L planned batch with optional grain, hop, yeast and water details. Fermentation profile: 19°C five days in band; conditioning 21°C two days; cold crash 3°C two days. At completion outputs go safe. The entire beer definition stays on server; controller receives only the immutable ordered fermentation profile, version/batch/job IDs and policy revision. No ingredient timing, mash or boil action. Indefinite post-run hold requires an explicit future feature.

### Job execution

1. Operator selects published recipe revision and online, idle, compatible device; sees summary and confirms start.
2. API validates the selected batch (or creates one against selected published revision), profile and device-policy revision, creates durable Job and ordered JobStages, records outbox command with full snapshot and unique command ID. One active or pending job per device.
3. API publishes command; controller validates all fields/capabilities, freshness, identity, local state and safety; durably records acceptance and snapshot before acknowledging.
4. UI distinguishes dispatch pending, accepted and running. No physical start is inferred from broker acknowledgement. Controller begins first stage only after valid start and local preflight.
5. Controller owns stage progression, local monotonic timing and closed-loop regulation. It persists transitions/checkpoints and emits actual state and events.
6. When job completes, cancels or faults, outputs go safe, terminal state is persisted/reported, API closes run and device becomes available only as appropriate.

Job reported lifecycle: Idle → Starting → Running (ReachingTarget/Holding) ↔ Paused → Completed/Cancelled/Faulted. Server also tracks DispatchPending, DispatchUncertain and CancelPending separately from reported device state. Pause freezes elapsed hold and sets outputs safe; resume requires explicit request and preflight, reacquires band and continues remaining duration. Cancellation is terminal; fault reset requires operator acknowledgement and successful preflight. No arbitrary remote relay toggles or bypass safety.

### Configurable per-device network-loss policy (P0)

Version and persist settings on the device. Both clients show latest requested revision vs last durably acknowledged revision (the acknowledgement time belongs to each immutable policy revision; derive applied revision from fresh state). Default Pause for a newly registered device until an operator confirms the threshold or selects Continue. Only configure while idle, through a non-retained configurePolicy command, durably acknowledge validated configuration and require matching policy revision in startJob. Reject starts if no valid locally installed policy.

| Mode | On sustained connectivity loss | On reconnect |
|---|---|---|
| Continue | Continue validated active job within local safety limits. Optional configured maximum offline duration causes safe pause when reached. A null maximum means no network-specific limit, a deliberate operator choice. | Reconcile actual stage and state. If already paused, require explicit resume. |
| Pause | Set verified safe outputs, persist Paused/ConnectivityLost, freeze elapsed timers. | Remain paused until explicit resume and local preflight. |

Use a monotonic local timeout since authenticated fresh server heartbeat; broker connectivity alone does not prove server health. Add non-retained server/device heartbeat topics, reconnect challenge and fresh session/sequence validation. Proposed 10 s heartbeat / 30 s loss threshold, configurable with validated bounds; short gaps within grace period do not alter progression. Server independently detects device staleness using Last Will and last-seen. Device never accepts new jobs offline. Display offline/stale and pending cancel/dispatch uncertainty in both clients; unconfirmed cancel is not successful. Fresh reconnect reconciliation before conflicting commands. Reboot always holds safe outputs and requires operator-confirmed resume regardless of configured policy; no powerless time counted. Safety faults/local stop override Continue. Persist transition events and report on reconnect.

## 7. MQTT contract (P0)

Use Eclipse Mosquitto on the home Pi, MQTTnet on server/Pi and a proven compatible Meadow implementation in P1. MQTT 3.1.1 baseline for interoperability, optionally negotiate MQTT 5 with verified compatibility. JSON UTF-8; use explicit Celsius, seconds, UTC ISO 8601 and schemaVersion=1. Document schemas and limits. Use one persistent connection per running component, reconnect with bounded exponential backoff/jitter; control loop never waits on network.

Prefix: brew/v1/devices/{deviceId}/

| Suffix | Direction | QoS | Retained | Purpose |
|---|---|---:|---|---|
| availability | Device → server | 1 | Yes | Online status; Last Will offline |
| capabilities | Device → server | 1 | Yes | Firmware, supported controls/bounds, protocol |
| state | Device → server | 1 | Yes | Actual state snapshot, active job/stage, boot ID, sequence |
| telemetry | Device → server | 0 | No | Periodic live readings; history is best effort |
| command | Server → device | 1 | **No** | startJob, pauseJob, resumeJob, cancelJob, requestState, resetFault, configurePolicy |
| heartbeat/server | Server → device | 0 | No | Fresh API availability; echo reconnect challenge |
| heartbeat/device | Device → server | 0 | No | Device heartbeat and reconnect challenge |
| acknowledgement | Device → server | 1 | No | Application-level accepted/rejected + reason |
| event | Device → server | 1 | No | Transition, completion, fault; durable replay |

Command example (abbreviated IDs, actual implementation uses opaque unique IDs):
```json
{
  "schemaVersion": 1,
  "commandId": "cmd-001",
  "type": "startJob",
  "deviceId": "fermenter-01",
  "jobId": "job-001",
  "issuedAtUtc": "2026-12-30T12:00:00Z",
  "expiresAtUtc": "2026-12-30T12:01:00Z",
  "recipeVersionId": "recipe-004-v2",
  "batchId": "batch-011",
  "profileId": "profile-002",
  "devicePolicyRevision": 3,
  "steps": [
    {"order":1,"name":"Fermentation","phase":"fermentation","targetC":19,"durationSeconds":432000,
     "toleranceC":0.5,"controlMode":"auto","timingMode":"fromTarget",
     "stabilisationSeconds":60,"reachTimeoutSeconds":21600}
  ]
}
```

Acknowledgement: schemaVersion, commandId, deviceId, jobId, accepted boolean, reason code, stateSequence, timestamp. QoS 1 delivers at least once, not exactly once. Persist command IDs and outcomes for replay/dedup; repeat identical results without repeating actions; reject same ID with different content. State/event carries eventId, bootId, sequence, timestamp and job/stage references. Never act on retained commands, expired starts or commands for another device or wrong active job. Reject starts when time cannot validate expiry; configure clock synchronisation. Commands require preconditions; local safety always wins. Broker acknowledgement does not imply device acknowledgement.

Start/stop commands are non-retained and not queued for offline devices: clean device subscription/session on reconnect; API retains command intent in its outbox and reconciles current state before bounded retry within expiry using the same ID. If acceptance remains uncertain, block conflicting starts until a fresh device state resolves it; cancellation while uncertain must not cause a later start replay. On reconnect republish capabilities/state and replay durable job events in sequence; server deduplicates and never moves backwards due to stale retained or out-of-order messages. Offline detection combines Last Will, last-seen timestamps and configurable heartbeat timeout (e.g. 30 seconds). On server restart rebuild from DB, subscribe and reconcile fresh state. Use a bounded local event queue/checkpoint; best-effort telemetry gaps explicitly visible; optionally add bounded QoS 1 historical backfill later.

Proposed telemetry every 10 seconds, heartbeat/state every 10 seconds and on transitions; independent of hardware control cadence, configured by platform and tested. One controller at 10-second intervals generates 8,640 readings/day. Provide configurable retention (initial 90 days, about 778k rows/device), aggregation for long-range chart views, and retain job summaries/events longer. Never allow telemetry disk/queue growth to block control.

## 8. Web, MAUI and shared API (P0)

Both clients are first-class; keep visual layouts platform-specific but maintain parity in supported operator workflows. Use one versioned HTTP API and SignalR subscription contract, shared DTOs/typed client/validation where compatible, and central server business rules. Clients do not access MQTT or database directly. Fetch authoritative initial snapshots, subscribe to authorised device/job updates, refresh/reconcile after connection loss. MAUI uses configurable LAN server address, platform secure token storage and TLS validation; website uses authenticated sessions and anti-forgery. Both enforce operator permission via API. Choose supported MAUI workloads/build agents and target OS matrix. Aspire remains a protected separate diagnostics UI accessible by a link in either client.

Screens:
- Home: device cards with online/stale, temperatures, target, current recipe/stage, estimated remaining hold time, heat/cool state, alerts, last update.
- Devices: registration, config/capabilities, calibration status, current run and diagnostic view, network-loss policy with acknowledged revision.
- Recipes: list, searchable versions, basic metadata, ordered fermentation-stage editor, temperature timeline, publish and duplicate. Preserve non-control data on edits.
- Batches: create/select against published recipe, basic metadata and linked jobs.
- Run: select recipe/device, preflight/confirm start, time/temperature chart, stage progress and actual state, pause/resume/cancel, clearly indicate acknowledgement pending, offline and fault.
- History: list completed/cancelled/faulted runs, chart measured vs target, stage boundaries, event audit, CSV readings export.
- Settings: retention, server/device status, link to protected Aspire dashboard.

API operations under /api/v1 (illustrative): GET/POST devices; GET/PUT devices/{id}; archive; GET/PUT devices/{id}/policy (requested/applied revision); list/create/update draft/publish/duplicate recipes; list/get recipe versions, full recipe round-trip plus field-specific profile updates preserving other fields; list/create/update batches; POST jobs with deviceId and batchId (server derives recipe/profile version); GET jobs/{id}; POST jobs/{id}/{pause|resume|cancel}; GET devices/{id}/readings?from=&to=&resolution=; GET job events. Use optimistic revision token on updates and return conflicts. Retire old endpoints after both clients migrate. Start returns 202 + job/command ID when durable request is created, not when execution confirmed. Validate with meaningful 400/409/422 responses as appropriate. Read endpoints paginate; API auth and operator permission required for writes, UI anti-forgery protection. Prevent competing starts in DB transaction; write job, active-device lease and outbox together. Test equivalent operator workflows on both clients including offline state, pending commands, policy configuration, history and export.

## 9. Physical control and safety (P0 release gate)

This is a controller for physical heating/cooling equipment. Software is not an independent safety system. Establish the actual sensor, actuator and electrical characteristics before selecting timing, PID, limits or energising loads. Obtain appropriate qualified electrical/hardware review; use independent rated overtemperature and electrical protection, proper enclosure and physical isolation/stop. No reliance on the website or broker for emergency shutdown.

- Use explicit safe output abstraction; verify active-low polarity and initial output state on real hardware. Existing code constructs PWM at a non-zero duty despite an off-state comment; treat this as a commissioning blocker.
- All exceptions, invalid/stale/non-finite readings, sensor disconnection, unsupported target, excessive temperatures and watchdog/control-loop failure drive a known safe state and latch a fault where appropriate. No stale power reuse. Clamp outputs to valid range and implement mutual exclusion.
- Choose control strategy and minimum on/off times appropriate to actual heating/cooling hardware; do not drive a refrigerator compressor with rapid PWM. Review existing signed PID handling, anti-windup and transitions. Separate local control cadence from telemetry and display.
- Demonstrate sensor validation and independent safety cut-outs with simulated and controlled bench testing before connection to real process loads. Test local stop while network is lost; restart does not energise loads before authorised preflight.

## 10. Observability, security and operations

Aspire dashboard is for developer/operator diagnostics: API and web traces, structured logs, error rates, MQTT reconnect and publish failures, message lag, job transitions, active device count, sensor-fault counts and safety-trip metrics. Pi device may export OTLP if supported; constrained Meadow sends structured events/metrics via MQTT which server instruments. Use deviceId/jobId/commandId correlation in logs/traces; avoid secrets and high-cardinality metric tags. Job history and temperatures live in BrewIoT DB, not solely in Aspire.

Require broker authentication, per-device topic ACLs and TLS with validation; server can publish commands/server heartbeat and read reports/device heartbeat; each device can only subscribe to its own command/server heartbeat topics and publish its own reports/device heartbeat. Reject unknown IDs. Keep credentials and certificates outside Git; rotate on replacement; inspect existing Wi-Fi config for placeholders/secrets before builds. Use signed/verified release artefacts as practical, no Internet port forwarding, VPN-only remote access if added later. Protect web operator controls and dashboard separately. Backups encrypted/protected as appropriate.

## 11. Delivery backlog and definition of done

| Epic | Deliverable and checkpoint |
|---|---|
| 1. Foundation/refactoring (P0) | Rationalise existing projects, remove obsolete code, canonical paths, .NET 11 server/Pi and supported MAUI tooling, shared contracts, pinned packages, separate Linux and MAUI CI. |
| 2. Persistence (P0) | Full recipe/ingredient/process/batch schema, dual EF provider configs/migrations, shared relational tests and legacy-data migration. |
| 3. Server deployment (P0) | ARM64 Compose, persistent SQLite, optional Postgres, Mosquitto, protected Aspire dashboard, backup/restore, HTTPS for both clients. |
| 4. MQTT/simulator (P0) | Protocol, broker ACLs, API subscriber, outbox, simulator, status/telemetry, policy and heartbeat/reconciliation. |
| 5. Profile/batch authoring (P0) | Round-trip full recipe model, basic metadata and versioned fermentation-profile editing and batches in web and MAUI. |
| 6. Job runtime (P0) | Start/ack, local timers/stages, pause/resume/cancel, checkpoints, offline policies, reconnect; accelerated simulated run. |
| 7. Pi controller (P0) | Complete Pi sensor/actuator adapters, independent safety review, controlled bench testing, systemd deployment. |
| 8. Monitoring and parity (P0) | Both clients live state/graphs/history/export, policy configuration, permissions and fault handling; Aspire telemetry/retention. |
| 9. Pi release (P0) | Independent two-node deployment, CI artifacts, smoke/soak, reboot and restoration tests, installation/upgrade docs. |
| 10. Meadow (P1) | Early compatibility spike, then Meadow adapter/package after Pi release; identical protocol and hardware acceptance criteria before support. |
| 11. Full recipe UI (P2) | Rich manual ingredient/recipe/process/packaging entry, measurements and optional calculations/import/export after scope agreement, parity in both clients. No new physical automation unless separately scoped. |

### Acceptance tests

- Recipe: create a complete beer record with grain/extract, hops, yeast, water, salts/other, mash/boil process and packaging/carbonation data and multi-stage fermentation profile. API round-trip quantities, units, orders and relationships precisely; profile-only edit from either client preserves other fields. Invalid subtype/unit/timing rejected. Copy version and prove original immutable; incomplete optional ingredients do not block valid control.
- Database: real SQLite and PostgreSQL shared suite; migrate, enforce constraints under competing starts, atomic outbox/lease, precise quantities/timestamps, history results and backup/restore. No automatic production engine switch; transfer tooling verified before cutover.
- Runtime: stage ordering, in-band timing, monotonic clocks, pause/resume, timeout, cancel/fault; fake sensors/time; signed output, interlock; controller never executes non-fermentation data.
- MQTT: malformed/cross-device commands, lost/duplicate ACK/event, expired commands, stale retained states, out-of-order telemetry, ACL enforcement, broker restart, API outage with live broker, stale heartbeats, policy revision mismatch.
- Client parity: create profile/batch in website, see it in MAUI, start in MAUI, monitor/pause in website, resume/cancel in either, see same actual state, policy revision, history and export. Repeat with roles reversed; simultaneous edits conflict cleanly. Both supported clients demonstrate every P0 operator workflow.
- Failure: test Continue and Pause on different devices, short/long outage, optional max-offline timeout, network reconnect, server reboot, controller reboot safe/recovery, local stop/sensor fault override Continue, full queue doesn't block control, restore backup.
- Hardware: Pi sensor, correct polarity/safe boot, interlocks, watchdog and actuator limits/timing; controlled thermal test and independent safety review before real load. Repeat on Meadow in P1.

P0 done when a fresh server Pi and separate controller Pi deploy from documentation, both web and MAUI demonstrate basic recipe/version/profile creation, batch assignment, start/ack, independent temperature regulation, configurable offline response, live progress, safe failure/recovery, history and Aspire diagnostics. Both database providers pass tests and complete schema round-trips. Rich non-control recipe authoring and Meadow are later milestones.

## 12. Remaining decisions

The decisions in section 1 are confirmed. Remaining inputs:

1. Exact Pi and Meadow model, sensor/ambient setup and heating/cooling equipment (compressor/fridge, Peltier or otherwise), plus independent safety provisions. Hardware-specific limits, polarity, timing and calibration require commissioning.
2. Which MAUI targets (Android, iOS, Windows, macOS) are required first? All supported targets must have full functional parity.
3. Confirm preferred network-loss defaults/limits per device. Proposed safe defaults: Pause and explicit reboot recovery; selectable Continue with explicit max-time configuration.
4. Whether rich manual ingredient editing should enter immediately after controller support or remain a later milestone. Full schema defined now; temperature-control workflow first as requested.
5. Existing database records to retain; no destructive reset without agreement.

## References

- Repository: https://github.com/bijington/BrewIoT/tree/bd80ccfde86df566ac7ba9cae3e54e62f4745123
- .NET support policy: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- Aspire Docker Compose deployment: https://aspire.dev/uk/deployment/docker-compose/
- Aspire standalone dashboard: https://aspire.dev/dashboard/standalone/
- MQTTnet: https://dotnet.github.io/MQTTnet/
- Mosquitto authentication: https://mosquitto.org/documentation/authentication-methods/
- Meadow releases and MQTT compatibility evidence: https://developer.wildernesslabs.co/Meadow/Release_Notes/v2/

- EF Core multiple provider migrations: https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/providers
- Npgsql EF Core provider: https://www.npgsql.org/efcore/
