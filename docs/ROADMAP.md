# BrewIoT — implementation roadmap

**Status:** [M0 audit](AUDIT.md) reviewed and approved. BIOT-004 and BIOT-005 verified in [CI run 52775703529](https://github.com/bijington/BrewIoT/actions/runs/52775703529) at `900e69d`. Linux server, SQLite smoke test, Pi ARM64 cross-build and all four MAUI builds passed. See [build notes](../README.md). [BIOT-006](CONTRACTS.md) verified locally with contract tests and SQLite smoke checks. [BIOT-007](RECIPES.md) verified locally against SQLite and PostgreSQL 17. [BIOT-008](RUNS.md) verified locally on SQLite and PostgreSQL 17. [BIOT-009](DATABASE.md) verified locally with both providers. [BIOT-010](OPERATOR-API.md) verified locally with authenticated HTTP smoke tests on both providers. [BIOT-011](ASPIRE.md) verified locally with both database profiles, mutual TLS Mosquitto, dependency recovery and dashboard telemetry. [BIOT-012](MQTT.md) verified locally with the live broker, TLS and two isolated device identities. [BIOT-013](DISPATCH.md) verified locally on SQLite and PostgreSQL 17 with live Mosquitto dispatch on SQLite. [BIOT-014](MONITORING.md) verified locally with both providers, Aspire logs and traces, OTLP metrics and authenticated SignalR recovery. [BIOT-015](SIMULATOR.md) verified locally with deterministic tests and registered simulator reports through Mosquitto. [BIOT-016](REGULATION.md) verified locally with simulated I/O and a virtual watchdog. [BIOT-017](PROFILE-RUNTIME.md) verified locally with accelerated profiles, restart and storage failure tests. [BIOT-018](DEVICE-MQTT.md) verified locally with simulated MQTT clients, lost ACK replay, both provider suites and API and broker restarts. [BIOT-019](DEVICE-MQTT.md#offline-behaviour--biot-019) verified locally with two simulated devices, both database providers, live policy acknowledgement and API loss with Mosquitto connected. Policy status is available through HTTP and SignalR. Client screens remain BIOT-023. [BIOT-020](OPERATOR-API.md#job-execution--biot-020) verified locally with SQLite and PostgreSQL relational tests and the authenticated SQLite Aspire workflow through Mosquitto, including simulated restart, cancellation and fault recovery. [BIOT-021](CLIENT-SESSIONS.md) implemented on M5. HTTPS web sessions, shared live stream recovery, role checks and certificate rejection verified locally. Mac Catalyst builds. Native secure storage and lifecycle checks remain unverified on target OSes. Agree release targets before packaging. BIOT-022 through BIOT-025 partial. [Web and Mac Catalyst walkthrough](CLIENT-SESSIONS.md#m5-walkthrough--1-january-2027) verified two-stage editing, conflicts, confirmed device policy, bidirectional live controls, matching history, export UI and Aspire telemetry. Provisioned secure storage and remaining target OS checks are open. BIOT-026 partial. Deployment settings with explicit temperature and timing limits, buffered probe calibration in simulation, PID/hysteresis and circulation fan demand are implemented. The [Pi inventory and commissioning plan](PI-COMMISSIONING.md) records the Pi Zero 2 W, both MAX31865 probe options and solid-state relays. Equipment details, operating limits and qualified review remain open. BIOT-027 partial. Selectable single-probe diagnostic verified with simulated MAX31865 SPI and DS18B20 Linux device files. Physical verification, output adapters, scheduling and watchdog remain open. BIOT-028 onward unstarted.
**Authority:** SPECIFICATION.md contains complete requirements and technical details. AGENTS.md governs implementation. This roadmap sequences those requirements; it does not replace them.

## Operating model

- P0 is the Pi-first release. P1 is Meadow support; P2 extends full recipe authoring. M0 is an audit/review gate, not a coding sprint.
- Individual BIOT IDs are proposed GitHub issue-sized tasks, not actual GitHub issue numbers. Dependencies refer to these IDs. If an item is too large after inspection, split it into smaller issues.
- Complete and verify each slice before starting dependent work. Parallel work is possible where dependencies allow, but avoid conflicting edits.
- For each issue, include the purpose, changes, acceptance checks, tests run, outstanding risks and PR summary. Do not mark complete without evidence. Keep application runnable where possible and preserve data.

## Milestones

| Milestone | Outcome | Priority | Gate |
|---|---|---|---|
| M0 | Baseline audit and implementation plan | P0 | User approves refactor sequence |
| M1 | Clean builds and architecture | P0 | Independent server/Pi/client build paths |
| M2 | Portable recipe/batch persistence | P0 | Both relational providers pass |
| M3 | Aspire/server and MQTT foundation | P0 | Local authenticated broker + real integration tests |
| M4 | Simulator and autonomous controller lifecycle | P0 | Accelerated multi-stage job and failure/reconnect cases |
| M5 | Web + MAUI operator features | P0 | Same end-to-end workflows and live status |
| M6 | Raspberry Pi hardware & deployment | P0 | Safe controlled hardware commissioning |
| M7 | Release readiness | P0 | Two-Pi end-to-end, backup/restore and packages |
| M8 | Meadow controller | P1 | Equivalent verified device contract |
| M9 | Rich manual beer-recipe authoring | P2 | Both clients preserve/author full model |

## M0 — baseline audit (user review required)

### BIOT-001 — Current checkout and build audit
- Dependencies: none.
- Scope: record HEAD/branch, inspect project tree, paths/case duplicates, frameworks, package versions, project references and test files. Baseline restore/build/test per platform where SDK available; inspect failures without hiding missing prerequisites.
- Acceptance: docs/AUDIT.md lists exact commands and outcomes, active vs legacy projects, build blockers, existing data schema and current endpoint mismatch; distinguishes inspected code from runtime-verified behaviour.
- Tests: baseline only. No source deletion or sweeping upgrade.

### BIOT-002 — Target architecture and data migration plan
- Dependencies: BIOT-001.
- Scope: map existing code onto specification; select retained/refactored/removed pieces, propose minimal project boundaries. Clarify MAUI workload and Meadow compatibility spikes.
- Acceptance: audit records dependency graph, recommended solution and concrete migration sequence, potential destructive changes, open decisions, and alternatives for retaining useful hardware code. No destructive migration or code reorganisation yet.

### BIOT-003 — Approval checkpoint and first slices
- Dependencies: BIOT-002.
- Scope: reconcile roadmap against audit, identify next small change and review with user.
- Acceptance: audit and revised task sequence presented; user can explicitly approve architectural changes. Stop coding until reviewed.

## M1 — foundation

### BIOT-004 — Canonicalise paths and remove obsolete scaffolding
- Depends: BIOT-003 approval.
- First confirm the integration base and preserve the local Meadow edit. Split path and reference fixes from subsequent cleanup. Verify exact Git paths on Linux before removing any scaffolding.
- Scope: resolve case-duplicate server directories and solution references; remove unused legacy projects/endpoints only after checking references and migration impact. Ignore generated DBs/artifacts and secrets; preserve useful records.
- Acceptance/tests: Linux case-sensitive restore/build paths work; no remaining references to removed projects; documented delta, reversible changes.

### BIOT-005 — Supported SDK and independent CI targets
- Depends: BIOT-004.
- Scope: .NET 11 server/Pi, compatible MAUI workloads, pinned SDK/packages, separate build/test paths and appropriate native build agents. Keep Meadow separate.
- Acceptance/tests: repeatable restore/build with server/Pi not requiring unrelated MAUI workloads; CI exercises supported targets, explicitly records unverified targets. Version choices documented.

### BIOT-006 — Shared contracts and domain boundaries
- Depends: BIOT-005.
- Scope: separate EF entities, application rules, versioned HTTP/MQTT DTOs and lightweight controller abstractions. Define units, enum/string compatibility, UTC convention and errors; preserve shared typed client architecture.
- Acceptance/tests: no EF/broker dependencies in clients, no server dependency in device core; contract serialisation and bounded/invalid DTO tests; architecture documented, no speculative boilerplate.

## M2 — full beer recipe schema, temperature workflows first

### BIOT-007 — Recipe version aggregate and full schema
- Depends: BIOT-006.
- Scope: build precise recipe/version, typed ingredient details, manual process steps, packaging/target water, fermentation profile/steps per spec. Configure portable numeric storage, required vs optional fields, FK/matching subtype/ordering/immutability rules.
- Acceptance/tests: complete sample beer recipe round-trips exactly with grain, extract, hops, yeast, water, salts/additions, manual mash/boil/packaging, profiles and metrics. Missing optional beer-formulation fields allowed. Reject invalid subtype, unit, timing, precision, linked step/version; published revisions immutable; profile-only edit preserves other fields. No non-temperature device automation.

### BIOT-008 — Device, batch and job persistence
- Depends: BIOT-007.
- Scope: devices and versioned acknowledged connectivity policy, BrewBatch and measurements, Job/stage snapshots, active-device lease, telemetry, durable events and command/outbox. Explicit indexes and archive semantics.
- Acceptance/tests: job references same published batch/profile, one lease per device under concurrent starts, terminal history and references preserved; atomic job/lease/outbox. Device and batch identities isolated.

### BIOT-009 — Dual provider composition and migrations
- Depends: BIOT-008.
- Scope: SQLite/Npgsql provider selection, separate migrations, design-time factories/runner, one initial schema per provider, no hidden database in container. Support default SQLite without Postgres service; optional Postgres profile.
- Acceptance/tests: initialise both real providers; identical recipe precision, UTC, constraints, ordering and job/outbox concurrency tests. Document source backup, transfer and verification procedure for future production switch (no automatic data copy merely by changing config).

### BIOT-010 — Shared v1 HTTP API for recipe/batch/device operations
- Depends: BIOT-009.
- Scope: authenticated basic metadata and profile CRUD/draft/publish/duplicate/archive, full DTO round-trip, field-specific edits retaining non-control info, batch/create/select, devices and policy read/write intent, pagination and optimistic concurrency.
- Acceptance/tests: contract tests on both DBs; immutable revisions, rejected stale edits, valid profile-only recipe usable, invalid/unpublished job rejected; meaningful error results; both clients use same contracts. Rich ingredient editor deferred.

## M3 — server, Aspire and MQTT

### BIOT-011 — Aspire app model and dev broker
- Depends: BIOT-005, BIOT-009.
- Scope: align resource names and startup dependencies, add Mosquitto and optional DB provider profile; stable compatible packages, local broker auth, secret configuration placeholders, health/readiness.
- Acceptance/tests: AppHost runs server/web/broker/API/DB, health available, dashboard receives logs/metrics/traces; no plaintext real credentials checked in. API reconnects to the broker. Web reconnects to the API through the shared client.

### BIOT-012 — MQTT topics, auth and wire contract
- Depends: BIOT-006, BIOT-011.
- Scope: exact versioned topic/payload schema, limits, QoS, Last Will, non-retained commands, bidirectional fresh heartbeat/challenge, per-device ACLs and TLS validation. API broker adapter and test harness.
- Acceptance/tests: known device can use own topics, cannot command or impersonate another; reject malformed/version mismatch, expired and retained command; broker restart/reconnect; no browser/client broker credentials.

### BIOT-013 — Server MQTT subscriber and durable dispatch
- Depends: BIOT-008, BIOT-012.
- Scope: background service, transactional outbox dispatch and retry, durable ack/event ingestion/dedup, retained state freshness handling, bounded best-effort readings, availability projection.
- Acceptance/tests: broker ack not job accepted; lost ACK and timeout yield uncertain state, conflicting starts locked out; duplicate event/command has one effect, stale/out-of-order messages cannot roll back state. Cancel intent prevents late start retry. Real Mosquitto integration and both DB providers.

### BIOT-014 — Observability, query and live event contract
- Depends: BIOT-013.
- Scope: OTel correlation/errors/health, bounded telemetry and indexed history queries, retention/downsampling, authorised SignalR channel and initial snapshot/reconnect.
- Acceptance/tests: API/web trace/log visible in Aspire; events/metrics correlated without secrets; authorised subscribers receive state changes; stale/offline and reconnect snapshot correct; telemetry processing doesn't block control. Historical data independent of dashboard.

## M4 — device runtime and simulator

### BIOT-015 — Shared device interfaces and simulator harness
- Depends: BIOT-006, BIOT-012.
- Scope: IClock, sensor, output, state store, IDeviceTransport, safety/temperature regulator interfaces; fake deterministic thermal plant and accelerated clock; simulated I/O physically isolated.
- Acceptance/tests: simulated device registers and publishes capabilities/state/readings; no GPIO required; fake time controllable, failure injection works; simulator cannot activate physical outputs.

### BIOT-016 — Local safety and regulation engine
- Depends: BIOT-015.
- Scope: actuator safe default, sensor validity/staleness, fault latch, local stop, watchdog abstraction, mutual exclusion, signed/clamped output, hardware-configurable timing. Keep runtime testable; don't choose actual compressor or heater tuning before hardware.
- Acceptance/tests: fake sensor faults/stale/NaN, overlimit, watchdog, exceptions, start/stop; safe state overrides all commands; never heat and cool together; output bounds enforced. No real load test.

### BIOT-017 — Autonomous profile execution and job state machine
- Depends: BIOT-016.
- Scope: validate entire profile snapshot, temperature-band stabilisation/holding, stage changes, monotonic timing, reach timeout, pause/resume/cancel/complete, durable job checkpoint and recovery-required reboot.
- Acceptance/tests: fake-clock accelerated multi-stage run, dwell modes and out-of-band behaviour, immutable stage snapshots, duplicate start, invalid target, cancellation and faults, reboot never energises outputs or counts powerless time. Ingredients never reach executable path.

### BIOT-018 — Device MQTT runtime and command idempotency
- Depends: BIOT-013, BIOT-017.
- Scope: persistent client, validated local identity, reconnect, command expiry, persisted outcome/dedup, bounded telemetry and event replay; actual snapshot/state publication independent of control cadence.
- Acceptance/tests: same command re-acks without rerun; wrong/expired/retained command rejected; lost ack, reconnect and server restart reconcile; bounded queue fails safely and cannot block regulator. Verify with simulator + broker.

### BIOT-019 — Per-device offline behaviour
- Depends: BIOT-018.
- Scope: versioned configurePolicy while idle with local durable ack; reject mismatched start policy. Continue vs Pause and optional maximum offline period. Server heartbeat failure even with connected broker, monotonic timeout, fresh challenge, reboot/physical safety override.
- Acceptance/tests: each mode on two devices; short loss within grace, max-offline pause, API outage with broker alive, reconnect with explicit resume when paused, expiry/replay and stale retained state handling; user sees pending vs applied policy. Continue never bypasses a local fault.

### BIOT-020 — Job API and simulated end-to-end vertical slice
- Depends: BIOT-010, BIOT-014, BIOT-019.
- Scope: authenticated start/pause/resume/cancel/reset with batch/version selection, device compatibility and policy preconditions; persist actual events/history.
- Acceptance/tests: via API test create/publish recipe, select batch, start simulator, receive real ack, run multiple accelerated stages, history and telemetry, cancel/fault/restart variants; competing starts, cancelled dispatch and uncertain state handled; prove changing recipe draft doesn't modify active job. Same relational tests run on both providers.

## M5 — web and MAUI feature parity

### BIOT-021 — Typed client, auth and live data base
- Depends: BIOT-010, BIOT-014.
- Scope: shared versioned API client/error mappings and SignalR subscription/reconnect; secure configurable server address/token storage for MAUI; authenticated web sessions, HTTPS, anti-forgery, authorised API and hub.
- Acceptance/tests: same auth rules, fresh snapshot/live updates and stale/uncertain status across both clients; invalid credentials/cert fail safely; no broker access from either. Agree supported MAUI OS targets before packaging.

### BIOT-022 — Recipe metadata/profile authoring and batch selection (both clients)
- Depends: BIOT-021, BIOT-020.
- Scope: list/search versions, draft/edit/duplicate/publish/archive, ordered fermentation stages, temperature timeline, basic batch metadata and linked revision. Preserve unexposed fields.
- Acceptance/tests: create from web/edit from MAUI and vice versa, conflict detection, basic profile valid with missing optional ingredients, same capability/timing validation, published revision immutable, non-control fields round-trip. No rich manual process editor needed yet.

### BIOT-023 — Device provisioning and offline policy UI (both clients)
- Depends: BIOT-021, BIOT-019.
- Scope: register and list devices, capability/online/last-seen and config, policy choice/thresholds, pending vs acknowledged revision and unsupported/active-job policy errors.
- Acceptance/tests: shared workflow tests on both clients for configure/ack, offline and rejected configuration, wrong revision blocks start; credentials never exposed to browser or leaked.

### BIOT-024 — Active job control and monitoring (both clients)
- Depends: BIOT-022, BIOT-023, BIOT-020.
- Scope: preflight/confirm, real ack status, current target/liquid/ambient, stage and hold remaining, heat/cool/fault, pause/resume/cancel, offline/pending uncertainty.
- Acceptance/tests: start MAUI, monitor/pause web, resume/cancel MAUI; reverse roles; live SignalR updates; offline cancel not falsely completed; no UI raw relay override. Home/dashboard works on intended screen sizes.

### BIOT-025 — History, charts, export, diagnostics (both clients)
- Depends: BIOT-024.
- Scope: batch/job history, measured vs target, timeline/events, fault/cancellation reason, bounded time-range data and CSV, protected Aspire link.
- Acceptance/tests: histories match in web/MAUI; gaps and timestamps accurate; paging/aggregation/export, retention, authorization; end-to-end accelerated run without refresh/polling device.

## M6 — Raspberry Pi hardware and separate deployment

### BIOT-026 — Pi hardware inventory and safe commissioning plan
- Depends: BIOT-016.
- Scope: confirm exact Pi/OS, PT100/MAX31865 configuration and ambient sensor, actuator types/polarity, independent protection, local stop and appropriate equipment-specific duty/minimum on/off constraints.
- Acceptance: owner confirms hardware characteristics and qualified safety review plan. No physical energising or wiring assumptions. Record limits/calibration/timing and measurable test criteria.

### BIOT-027 — Pi sensor and actuator adapters
- Depends: BIOT-026, BIOT-017.
- Scope: complete hardware-specific read/validation/output abstractions using appropriate GPIO/SPI supported dependencies; address sensor failure and safe boot/stop, scheduling and watchdog.
- Acceptance/tests: unit/fake tests plus controlled bench evidence of sensor readings, correct polarity/safe state, output mutual exclusion, equipment-specific timing. No full thermal loads without safety sign-off.

### BIOT-028 — Pi controller packaging and persisted state
- Depends: BIOT-027, BIOT-019.
- Scope: pinned ARM64 executable, restricted user/systemd service, access only needed GPIO/SPI, config and secret permissions, durable checkpoints and upgrade/restart workflow.
- Acceptance/tests: install on target Pi, start on boot, identify/report to home server, reconnect, physical local stop; reboot requires recovery, local policy durable and validated. Provide rollback/removal instructions.

### BIOT-029 — Safe thermal validation
- Depends: BIOT-028, BIOT-026.
- Scope: controlled equipment-specific commissioning with operator and independent protection, verify actual tolerances and behaviour; no generic PID values assumed safe.
- Acceptance: documented hardware results/sign-off and fault injection (sensor, network, server, controller reboot, local stop) with actual safe outputs. Record unmet performance criteria honestly.

## M7 — home deployment and Pi-first release

### BIOT-030 — Production server Compose and ARM64 packaging
- Depends: BIOT-011, BIOT-014, BIOT-009.
- Scope: web/API/broker/dashboard HTTPS/authenticated LAN routes, optional Postgres profile, persistent volumes, pinned ARM64 images, health, restart, migrations, bootstrap instructions. Avoid requiring dev AppHost on production.
- Acceptance/tests: deploy on clean supported home Pi, both clients reach authorised API; dashboard protected, broker uses ACL/TLS, all services restart after reboot; DB history available.

### BIOT-031 — Operational recovery, backup and upgrade
- Depends: BIOT-030, BIOT-028.
- Scope: backup/restore, upgrade/rollback, versioned configs, telemetry retention, health and recovery procedures. Document prospective Postgres transfer/verification; real migration tool required before cutover, not for initial SQLite.
- Acceptance/tests: restore recipe/batch/job records into fresh deployment, secure backups, tested restart/upgrade with no unexpected automatic start. No restore overwriting live data without approval.

### BIOT-032 — P0 acceptance and release package
- Depends: BIOT-025, BIOT-029, BIOT-031.
- Scope: two-Pi end-to-end, MAUI target packaging and parity tests, simulator/DB/MQTT/full schema regression, failure and soak tests; release notes and install docs.
- Acceptance: fresh deployments, demonstrated fermentation workflow from both clients, autonomous job and configured offline handling, safe faults and local stop, matching history, diagnostics, backups; CI artifacts for supported targets. Explicit hardware sign-off. No Meadow claimed until P1. All P0 gates in specification satisfied or the release is clearly not complete.

## M8 — Meadow (P1 after Pi; early compatibility spike optional)

### BIOT-033 — Meadow runtime capability spike
- Depends: BIOT-006; can investigate read-only during M0 but implementation follows Pi.
- Scope: actual F7/SDK, MQTT/TLS support, serializers, memory, timers, flash checkpoint wear and I/O limitations; choose compatible transport/target without disrupting Pi.
- Acceptance: documented reliable publish/subscribe/reconnect and validated transport security/checkpoint feasibility on target; explicit blockers if hardware unavailable.

### BIOT-034 — Meadow adapter deployment and parity
- Depends: BIOT-033, BIOT-032.
- Scope: shared execution runtime adapters, local safety/watchdog, display, deployment/config packaging.
- Acceptance/tests: same broker/server/recipe contract without new control logic, equivalent replay/offline/fault/thermal safety test suite and real hardware sign-off; release package and instructions. No regression in Pi.

## M9 — rich non-control recipe authoring (P2)

### BIOT-035 — Full ingredient/process/packaging editor
- Depends: BIOT-032.
- Scope: web+MAUI manual full recipe data entry, water/ingredients/subtypes and timings, manual process notes/packaging and batch measurements using existing model. No automated mash/boil/ingredient control.
- Acceptance/tests: both clients round-trip/edit full recipe, precision/order/versioning and optional values; same validation and preserved executable profile.

### BIOT-036 — Brewing calculations and interchange scope
- Depends: BIOT-035 and new user-approved scope.
- Scope: investigate/define formulation calculations, scaling, BeerXML/BeerJSON mapping. Design and test separately; not assumed P0 or included without agreement.
- Acceptance: explicit scope, validated calculation algorithms and standards compatibility agreed before implementing; both clients parity. Existing fermentation behaviour unaffected.

## Release test checklist

- [x] Actual current repository audit, review and approved refactor plan.
- [ ] Real SQLite and PostgreSQL migration/API/concurrent dispatch suite.
- [ ] Full beer recipe round-trip, immutable versions and preserved non-control data.
- [ ] Deterministic simulator: multistage run, all lifecycle commands and safety faults.
- [ ] Broker ACL/TLS, duplicate/expired/retained/out-of-order messages, lost ACK, uncertain start.
- [ ] API heartbeat failure even with live broker, per-device Continue/Pause/max-offline, reconnect and reboot.
- [ ] Website + MAUI equivalent features and auth, both directions of cross-client job control.
- [ ] Actual ARM64 home Pi and controller Pi deployment, restart, protected diagnostic UI, history and backup/restore.
- [ ] Controlled hardware commissioning, physical stop and independent safeguards.
- [ ] Release docs, CI and packages, documented unverified platforms and explicit blockers.

A checked item requires evidence; an unavailable toolchain or hardware is a blocker, not a pass.
