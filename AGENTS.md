# BrewIoT — instructions for coding agents

## Read first

- [Specification](docs/SPECIFICATION.md) is the agreed product scope and acceptance criteria.
- [Roadmap](docs/ROADMAP.md) is the ordered implementation backlog; complete only the requested slice.
- [Handoff](docs/HANDOFF.md) describes the first audit task and approval gate.
- Read any more specific AGENTS.md applicable to the files being changed. Existing code is evidence of current behaviour, not necessarily the desired design.

## Product constraints

BrewIoT is a local-first .NET home-brewing platform. The server runs on an ARM64 Raspberry Pi with Aspire diagnostics, API, website, SQLite by default and Mosquitto. A separate Raspberry Pi is the first physical controller; Meadow is a follow-on target. The web and .NET MAUI clients are equally supported for the released workflows. There is no Internet/cloud dependency for normal operation.

Design and persist the full beer-recipe model now, including ingredients and manual brewing steps. P0 automation and authoring workflows intentionally focus on fermentation, conditioning and cold crash. Manual ingredient/process authoring and calculations are later milestones; preserve these fields during profile-only edits. Never enable mash/boil/ingredient automation by accident.

## Architectural boundaries

- The API owns domain rules, authorisation, recipe versioning, batches, durable job intentions and history. Web and MAUI use the same versioned HTTP and SignalR contracts and share a typed client where beneficial. No client accesses a broker/database directly.
- EF Core persistence is isolated. SQLite is the default; PostgreSQL via Npgsql is a supported alternate provider. Register the provider at the composition root, maintain separate migrations and snapshots, and run relational integration tests against both. Avoid provider-specific business logic; isolate any justified optimisations. Canonical units, UTC timestamps and explicit precision/constraints are contractual.
- Separate beer recipe/version, fermentation profile, actual brew batch, and controller job. Published revisions and run snapshots are immutable. Controller receives only an executable fermentation snapshot and identifiers, not entire recipe ingredients.
- Use MQTT for server/device communication, with versioned bounded DTOs, distinct command/state/telemetry/event topics, per-device topic ACLs, validated TLS, durable command IDs/application acknowledgements, idempotency and expiry. Commands must not be retained. MQTT delivery acknowledgement is not physical execution.
- Job + active-device lease + outbox are one transaction. Do not release a lease while a dispatch is uncertain. Reconcile fresh device state on reconnect; reject conflicting starts.
- Device owns local progress, control and safety. Network, storage, display and telemetry cannot block the regulator. Share a small runtime with abstractions for clock, sensors, actuator, policy, transport and checkpointing; do not depend on server, EF Core or a heavyweight host in that runtime. Keep Meadow compatibility in mind without blocking the Pi release.
- Version per-device connectivity policy; confirmed local revision required for job start. Continue or pause as configured. Detect API loss even if broker stays connected. Restart always requires explicit operator recovery; safety overrides all policies.

## Implementation conventions

- Prefer straightforward, idiomatic C#, nullable reference types and async I/O. Match useful local naming/formatting conventions; use meaningful types and explicit units rather than magic values.
- Upgrade server/Pi to supported .NET 10 LTS with compatible pinned packages; verify actual SDKs and Meadow/MAUI compatibility. Do not add packages without a clear need; keep dependencies directed inward, avoid abstraction layers with no concrete benefit.
- Use cancellation tokens, bounded retries/backoff, bounded queues and structured logging. No swallowed exceptions, blocking networking in hardware loop, fire-and-forget mutable domain state or uncontrolled tasks.
- Avoid duplication of business rules between the web and native UI. UI layout may differ, functionality may not. Use explicit DTO mapping; no leaking EF navigation graphs, credentials or sensitive logs.
- Use deterministic time in tests (fake clock), inject physical I/O, and provide a simulator that cannot energise physical hardware.
- Keep paths case-consistent on Linux. Prefer reversible, focused changes and independent build targets. Do not preserve unused scaffolding/legacy endpoints solely for compatibility, but first check references and data impact. Do not introduce unnecessary projects just to match a suggested diagram.
- Do not delete user changes or unrelated assets. Do not commit secrets, Wi-Fi config, databases, local device IDs or generated build outputs. Use sample configs with placeholders. Do not force-push or rewrite Git history. Ask before destructive DB migrations/resets.
- Do not assume current repository structure or dependencies equal the reviewed snapshot. Record the actual checkout commit and verify current files.

## Physical safety release gate

Never assume software is an independent safety mechanism. Hardware polarity, alarm limits, watchdogs, independent overtemperature/electrical protection, local stop and suitable cooling/heating equipment constraints must be verified before energising real loads. Simulated and bench tests come first. Default all outputs to a verified safe state at boot, fault, pause, cancellation and completion. Reject bad, non-finite, stale sensor readings; avoid simultaneous heat/cool. Never use arbitrary relay control or rapidly PWM a compressor. Controller must not depend on broker, UI or API for emergency stop. Do not claim real hardware tested unless it actually was, and require operator confirmation for physical commissioning.

## Testing and reporting

Before a change, inspect source and test/build commands; run a baseline where feasible. Each issue should add/update focused tests, run relevant build/test/lint, and update docs/contracts/migrations together. Keep server and Pi build/test independent of optional MAUI or Meadow workloads. For MAUI use appropriate target OS build agents; report unsupported targets or unverified builds explicitly.

Minimum coverage by milestone:
- unit: recipe invariants, profile timing, fake sensors/clock, safety state machine, dedup, offline policy;
- relational: SQLite and PostgreSQL migrations, exact recipe round-trip, concurrency, durable outbox and active-job lease;
- integration: real broker, authentication/ACLs, stale/out-of-order/duplicate messages, reconnect/uncertain dispatch;
- end-to-end: same Web/MAUI operator workflows and live state, simulated accelerated multi-stage run;
- hardware: controlled bench and thermal validation, documented evidence, local stop and recovery, operator sign-off.

Before reporting a task done: state actual changes, test commands and outcomes, any skipped/unavailable checks, blockers, assumptions and next issue. Update the roadmap status only for verified completed work. Where an acceptance criterion is not met, mark it blocked or partial, not done. Use no unapproved scope expansion. Start the first task as an audit only; present findings and the proposed plan before substantial architectural changes.
