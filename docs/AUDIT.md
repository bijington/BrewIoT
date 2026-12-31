# M0 audit and proposed first changes

**Review required for BIOT-003.** Use the handoff revision as the proposed integration base after confirming the branch and preserving the local sensor edit. The two trees have different persistence implementations. Starting a schema upgrade against local main would miss the existing SQLite migration.

## BIOT-001 · Which code was inspected

`git status -sb`, `git rev-parse HEAD`, `git remote -v` and `git rev-parse origin/main` identified https://github.com/bijington/BrewIoT.git and two baselines.

- **Local** main at `96e4b31c34a8d6081683997ae1de8f4800bfb067`, behind by 21 commits. Untracked AGENTS.md, docs, extracted handoff and archive. The working copy removes two imports from `device/BrewIoT.Device.Meadow/Sensors/Max31865TemperatureSensor.cs`. Upstream rewrites this file. Compare the edit manually before integrating.
- **Handoff** cached origin/main at `bd80ccfde86df566ac7ba9cae3e54e62f4745123`, exactly the specification baseline. Compared via `git diff --stat HEAD origin/main` and `git archive origin/main`. No fetch, checkout, merge or assumption about live remote HEAD.

### Project graph and package inventory

From `git ls-files`, `git ls-tree -r --name-only origin/main`, both BrewIoT.sln files and project XML. Short names below omit BrewIoT and area prefixes. Arrows denote direct project references. Eight local solution entries grow to ten at handoff. A dash means no project dependency.

| Project | Local | Handoff changes |
|---|---|---|
| Server.AppHost | net9.0 → ApiService, Web. Aspire SDK/hosting/PostgreSQL 9.2.0 | Aspire SDK/hosting 9.5.2, Toolkit SQLite hosting 9.9.0 |
| Server.ApiService | net9.0 → Shared.Models, ServiceDefaults. Aspire.Npgsql 9.2.0, Dapper 2.1.66, Swashbuckle 7.3.1, OpenAPI 9.0.0 | Adds Data, replaces Npgsql registration with Toolkit SQLite EF 9.7.2, EF Design 9.0.0 |
| Server.ServiceDefaults | net9.0 — HTTP resilience 8.10.0, discovery 8.2.2, OpenTelemetry 1.9.0 | Same |
| Server.Web | net9.0 → Shared.Models, ServiceDefaults. EF SQLite, SQL Server, Design, Tools and scaffolding 9.0.0 | Same references, expanded device pages |
| Server.Data | Outside local solution, net8.0 — EF SQLite and scaffolding 9.0.0 | In solution, adds EF Design 9.0.0 and migrations |
| Shared.Models | net9.0 — | netstandard2.1 |
| Client | MAUI net9.0 Android, iOS, Mac Catalyst, Windows on Windows — Controls via MauiVersion, MVVM 8.4.0, Refit 8.0.0, logging 9.0.0 | → Shared.Models |
| Device.Pi | net9.0 — GPIO and IoT bindings 3.2.0, Hosting and HTTP Polly 9.0.4, HTTP resilience 9.4.0 | Same |
| Device.Meadow | netstandard2.1 — F7, Foundation and LCD 2.* | Pinned 2.3.0 → Device.Api |
| Device.Api | Absent | netstandard2.1 → Shared.Models, System.Text.Json 9.0.6 |

Both exclude `server/_BrewIot.Server.ApiService` (net8.0 → Data and net9.0 ServiceDefaults, Aspire Npgsql EF 9.0.0). No incoming solution dependency. Treat this incompatible legacy graph as an export/reference candidate only.

**Linux blocker.** Both solution files spell server paths `BrewIoT.Server.*`. Git stores projects under `BrewIot.Server.*`. The uppercase-T ApiService directory contains the HTTP sample, so checking directory existence alone misses the error. Local AppHost/API/Web references also use uppercase T for sibling projects. Handoff uses lowercase t in those references but retains the solution mismatch. A case-insensitive Mac can resolve both names to one output directory. Handoff solution restore actually reported an existing ServiceDefaults obj/project.nuget.cache under the alternate casing. Linux failure is predicted from Git paths, not a Linux run.

## Baseline evidence

`uname -sm` gave Darwin arm64. `dotnet --list-sdks` listed 8.0.408, 9.0.100, 10.0.103 and 11.0.101. No repository global.json. The selected SDK was 11.0.101. `dotnet workload list` showed maui 11.0.0/11.0.100. README has no build instructions. No tracked test project, CI workflow or deployment stack found.

Initial in-place `dotnet restore BrewIoT.sln` stalled on sandbox MSBuild and NuGet access and was stopped. Retried in temporary exports, local HEAD plus the sensor edit and separately the handoff tree. Local cache-only restore with `--source "$HOME/.nuget/packages"` gave NU1101/NU1102, so repeated with normal NuGet sources in a copy of that tree. Commands from each export root (zsh, default Debug) were

```sh
export DOTNET_CLI_USE_MSBUILD_SERVER=0
for p in BrewIoT.sln device/*/*.csproj server/B*/*.csproj shared/*/*.csproj client/*/*.csproj; do
  dotnet restore "$p" --disable-build-servers
  dotnet build "$p" --no-restore --disable-build-servers
done
dotnet test BrewIoT.sln --no-build
```

| Target | Local restore / build | Handoff restore / build |
|---|---|---|
| Solution | Failed / failed | Failed / failed |
| AppHost, ApiService, ServiceDefaults, Web, Data, Shared.Models, Pi individually | Passed / passed | Passed / passed |
| Device.Api | Absent | Passed / passed |
| Meadow | Passed / failed CS1061 | Passed / failed CS0246 |
| MAUI | Failed / failed | Failed / failed |
| Solution test | Exit 0, no test output | Exit 0, no test output |

- Both restores reported existing generated files (local ApiService props, handoff ServiceDefaults cache). Failed solution restores leave incomplete assets. Judge individual paths by their separate restores. No tests evidenced on either tree.
- Local Meadow.F7 resolved to 2.5.0. AmbientTemperatureMonitor and TemperatureController expect missing ITemperatureSensor.StartUpdating/Temperature members. Handoff Pt100Controller.cs line 10 still references Max31865TemperatureSensor while the replacement declares Max31865.
- SDK diagnostics include NETSDK1202 for all three Mac-hosted net9 MAUI targets, NU1015 for unresolved Microsoft.Maui.Controls version and NETSDK1135 during build. Windows excluded on this OS. No packaging tested.
- NuGet emitted NU1904 for Aspire.Dashboard.Sdk.osx-arm64 and NU1903 for Aspire.Hosting.AppHost (9.2.0 local, 9.5.2 handoff), plus NU1902 for OpenTelemetry.Exporter.OpenTelemetryProtocol 1.9.0. Prioritise dependency review in BIOT-005 before deployment. Nullable warnings also remain.
- No legacy underscore build, Linux CI, pinned SDK 10 build, native launch, database access, migrations, broker, simulator, physical tests or deployment. The API can migrate on startup and Pi code opens SPI. Build results establish compilation only.

### Behaviour from source inspection

- Local AppHost and API Program.cs agree on PostgreSQL resource `beer`, with a persistent volume. In ApiService/Controllers, DeviceController and JobController use static sample collections. Stage GET fabricates a pending stage. RecipeController queries `Recipe(Id, Name, Version)` through Dapper, converts exceptions to an empty result and echoes POST without saving. No corresponding tracked creation script found. Data/Contexts/DeviceContext.cs exposes only Devices and is outside this path.
- Handoff AppHost provisions SQLite `my-database`, API requests `brewdb` and calls Database.Migrate at startup. WaitFor calls are commented. Verify configuration before any launch. Device CRUD and readings now use EF. Recipe POST writes only name/version and echoes input, GET lacks step loading. Job POST checks any past job on the device and writes DeviceId alone despite required RecipeId. Expect FK failure without a matching default key. No stages, batch, snapshot, policy, lease or dispatch. Some GETs return EF objects directly.
- Both APIs route GET `/job/stage/{deviceId}` and POST `/device/reading/{deviceId}`. Local Meadow/DeviceApi.cs has commented calls and handoff Device.Api creates clients per request for `/jobstage/1` and `/readings/{deviceId}`. Neither route matches. Web/DeviceApiClient.cs uses discovery and matches device/latest-reading and recipe paths. Keep Razor Pages and device forms. Recipes/Edit.cshtml.cs has commented persistence. Review HTTP failures before showing success. MAUI Devices/Recipes Refit interfaces use device/readings and recipe routes but local service extensions split localhost ports 7207/7466, handoff MauiProgram.cs uses localhost:7207. Keep Shell, MVVM and navigation, replace address and duplicated contracts. No common authenticated v1 API, live hub or broker integration found.
- Pi/Program.cs resolves PiApplication without registering it and passes CancellationToken.None. PiApplication.cs loops sequentially at five-second intervals. TemperatureController.Read opens real SPI, sensor construction and temperature return are commented and Write lacks active relay logic. Keep host and SPI configuration as adapter starting points. A build does not prove startup or simulation.
- Handoff Meadow Controllers/JobController.cs fixes cold crash at 2°C. TemperatureController.cs creates two PWM ports at 0.2 before inversion, starts ports before assigning duty, and selects by temperature with signed PID output. Do not infer safe polarity, tuning or timing. Preserve display, LM35 and MAX31865/PT100 conversion and fault logic for comparison against fixtures. Prefer a verified Pi binding, port only missing tested logic, keep Meadow-specific drivers separate. Replace static jobs and sequential blocking I/O. No hardware or controller run.

## BIOT-002 · Target boundaries and data plan

Keep AppHost for development, ServiceDefaults for diagnostics, Razor Web and MAUI as two front ends. Keep application rules in API feature folders initially. Extract a domain library only if dependencies require it. Recommended compile-time directions are

```text
AppHost → API, Web
API → Data, ServiceDefaults, HTTP contracts, MQTT contracts
Web → ServiceDefaults, typed HTTP/SignalR client → HTTP contracts
MAUI → same typed client
Pi / isolated simulator / later Meadow → Device.Core
platform transport adapters → Device.Core ports + bounded MQTT contracts
```

Evolve Shared.Models into versioned HTTP DTOs. Keep the small wire subset independent of full recipe DTOs. No EF in clients or device core. No GPIO references in the simulator. Only the API composes persistence, authorises operations and projects immutable fermentation snapshots. Create job, unique device lease and outbox atomically. Keep the lease through uncertainty until fresh reconciliation or audited recovery. MQTT commands expire, are never retained and require durable device acknowledgements. Local safety, monotonic execution, checkpoint recovery and acknowledged per-device policy remain independent of network/display. Loss of fresh API heartbeat counts even with a connected broker. Reboot always needs operator recovery.

### Legacy conversion and rollback

Treat the PostgreSQL volume, any external SQLite files and legacy deployments as unknown until inventoried. The tracked Web/RecipeContext-*.db is zero bytes locally. That says nothing about installed systems. Handoff Data/Migrations/20251112192245_InitialCreate.cs and BrewContextModelSnapshot.cs describe six SQLite tables. Several FKs cascade on delete. Do not use existing hard deletes for cleanup.

1. Identify actual sources, schema history, timestamp zones, units and retention requirements. Resolve outstanding runs before maintenance, stop writers, take consistent protected backups and restore to isolated copies. Export source keys and raw values read-only. Never infer production data from sample lists.
2. Create a separate target using one BrewContext, SQLite default and Npgsql alternate, separate provider migration assemblies/snapshots, API-owned runner and explicit BrewDb configuration. Build a repeatable source/table/integer-ID to UUID map. Keep original IDs and a rejection report.
3. Import Devices with explicit Unknown/Meadow mapping, require provisioning and acknowledged policy before starts. Import Recipes as separate draft revisions preserving legacy version metadata. RecipeSteps has nullable RecipeId and no order, temperature or duration. Shared Device.cs adds nullable target and at handoff TimeSpan duration, neither persisted here. Preserve incomplete steps for operator repair, quarantine orphans and ambiguous revisions, never invent executable defaults.
4. Implement the full specification §6 aggregate including typed ingredients, manual processes, water, packaging and profile. Unknown optional data stays absent. Validate exact scaled integers, ordering, matching subtypes and same-version links. Test profile-only edits preserve other fields. Publish immutable versions only after validation. Only fermentation, conditioning and cold crash can execute.
5. Jobs reference devices and recipes, JobStages reference jobs and steps with status and start/end times. Preserve as legacy history unless verified batch, version, policy and snapshot provenance exists. Never generate a dispatch from import. DeviceReadings has REAL liquid/ambient/target and TEXT DateTime without boot/sequence provenance. Preserve raw history separately where UTC, precision or identity cannot be verified. Never silently round or present imported readings as live.
6. Dry-run empty and upgrade paths on file SQLite and ephemeral PostgreSQL. Reconcile counts including rejects, IDs, FKs, timestamps and precision. Exercise competing starts, rollback of failed outbox writes, backup restore and both clients. Cut over only after approval, retain source read-only, no dual writes. Before new writes, rollback by restoring original configuration and source. After new writes, freeze and reconcile deltas first. Dropping tables, replacing databases, pruning history or removing tracked data requires separate review.

## BIOT-003 · Proposed sequence for approval

1. **BIOT-004a** Confirm the base, preserve local changes and use a working branch. Consolidate server paths under BrewIoT via intermediate Git names, merging the HTTP sample safely. Update solution and project references together. Verify all paths against Git and restore/build server and Pi on case-sensitive Linux. No functional changes.
2. **BIOT-004b** Check callers, tooling and data ownership. Separately retire unused underscore API, generated clutter and obsolete Web EF dependencies after removing scaffold references. Ignore generated DBs and private config, retain placeholders only (tracked Meadow Wi-Fi credentials are commented). Keep controller HTTP until MQTT cutover and old UI endpoints until both clients migrate.
3. **BIOT-005** Pin a tested .NET 10 SDK and compatible stable packages. Recheck NuGet advisories, split server/Pi CI from MAUI and Meadow. Add a host-resolution test with fake I/O for Pi before fixing registration and cancellation. For MAUI verify explicit Controls version, workload, Android SDK/JDK, Apple Xcode/signing and Windows agent against agreed targets. Require build, launch and API smoke evidence per supported OS.
4. **BIOT-006** Introduce DTO boundaries and serialization tests. Spike a small netstandard2.1 core or proven compatible subset. Defer F7 proof to BIOT-033 including SDK/firmware pairing, sensor API, TLS validation, MQTT reconnect, bounded JSON memory, timers and flash wear. Use separate transport adapters if necessary. Keep Pi independent.
5. **BIOT-007–010** Start dual-provider test fixtures alongside schema work, finish migrations and import checks before exposing CRUD. Follow M3–M7 in order with authenticated messaging, deterministic simulator, parity and commissioning gates. BIOT-011 wording corrected to keep Web off the broker as specified. No product scope change.

**Decisions now** — Approve or adjust the handoff base, minimal boundaries, separate-target migration strategy and BIOT-004a first. Identify any PostgreSQL volumes, SQLite installations or exports to preserve. Approval of this plan grants no destructive reset.

**Before later gates** — Select initial MAUI platforms before BIOT-005. Confirm Pause thresholds and Continue limits before policy implementation. Confirm Pi, probes, actuators, polarity, independent protections and local stop before commissioning. Retain rich manual editing in M9 unless explicitly reprioritised.
