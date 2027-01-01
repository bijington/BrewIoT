# Web and MAUI sessions · BIOT-021

M5 starts from M4 commit `bd4c3b0`. Both clients use [OperatorConnection](../shared/BrewIoT.Shared.Models/V1/OperatorConnection.cs), the [versioned HTTP client](OPERATOR-API.md) and the authenticated [SignalR stream](MONITORING.md). Neither needs broker or database credentials.

## Connecting

1. Configure distinct, randomly generated reader and operator tokens in protected configuration. Under Aspire use AppHost secrets `Parameters:monitor-reader` and `Parameters:job-operator`. For standalone API hosting use `Authentication__ReaderToken` and `Authentication__OperatorToken`. Use 32 random bytes encoded as hexadecimal per token. Keep the dashboard separate and private.
2. Run the HTTPS profile of the [development stack](ASPIRE.md). Aspire supplies the HTTPS API origin to the website. For standalone web hosting set `Operator__Api` to an HTTPS origin such as `https://brew.local:7207`. The hostname must match a trusted certificate. Configure HTTPS on the website too. The diagnostic HTTP launch profile cannot serve authenticated pages.
3. Open the HTTPS website and enter a token. On MAUI enter the reachable API origin and token together. A physical phone needs a LAN hostname and trust chain valid on the phone. Localhost on the phone points to the phone itself.
4. Select a controller to see its current status. Reader and Operator can monitor. Recipes and Devices require Operator. MAUI also lists controllers on Status. The controller picker loads the first 100 devices. The disposable recipe preview is still separate.

## Register a controller and set offline behaviour

1. Open **Devices** as an operator. Register a name, platform, firmware and protocol version. Use protocol 1 for the current controller. Select the device to view its UUID. Install that identity and broker credentials locally through the [controller provisioning process](MQTT.md). Registration alone cannot establish a trusted connection.
2. Check last contact and the last reported heating, cooling and temperature limits. Capability reports can outlive a connection. Refresh to check current state.
3. Confirm the initial Pause setting or choose Continue. Enter the loss threshold in seconds (15–86400). Pause freezes progress with outputs safe until explicit resume. Continue keeps local control within safety limits. Enter a maximum offline duration from the threshold through 2592000 seconds, or deliberately select no limit. Restart always requires recovery.
4. Request the policy and refresh to compare the requested, acknowledged and currently reported revisions. Offline requests wait for a fresh idle controller. A confirmed revision requires both a durable acknowledgement and a matching fresh report. Resolve active work before editing. If a request expires or is rejected, review settings and request a new revision.

## Run a batch

On Home (web) or Status (MAUI), select a controller and an open batch from a published recipe. The pickers load up to 100 devices and the latest 100 batches. On web you can also open a selected batch from Recipes. Choose **Check before start**, review the controller ID, batch, published revision, offline policy and ordered holds, then confirm. The API checks availability again. Refresh before retrying any request that timed out.

Both roles can monitor. Operators can pause, resume or request cancellation. A command acknowledgement and the controller report are shown separately. Hold remaining uses the reported accumulated hold time. Temperatures, outputs and sample fault flags require a matching boot, job and stage and a reading less than 30 seconds behind fresh state. Only a matching rejected or expired pause or resume can be retried while pending. Stale connections clear live details. A device offline from the API can still be running. A cancellation request can remain unconfirmed until the device reconnects. The local stop remains essential.

## Session behaviour

The API checks each credential and exposes `GET /api/v1/session` with `canOperate`. A client role controls navigation only. The server authorises operations. Plain HTTP API authentication is disabled by default. Only the isolated development harnesses opt into `Authentication__AllowLoopbackHttp` on loopback.

The website verifies the token and stores it in a bounded, in-process session. A Secure, HttpOnly, SameSite Strict cookie identifies the session. Sign out, expiry after 30 minutes, cache eviction or a web restart requires sign-in again. Razor form POSTs use anti-forgery validation. The website relays status to the browser via same-origin server-sent events. Browser scripts receive no API token.

**Sign in and save** stores the validated HTTPS origin and token together in platform SecureStorage. MAUI checks this pair at launch. Editing the address clears the token input. **Sign out and forget** removes the pair. If secure storage is unavailable, explicitly select **Sign in for this session only**. This keeps credentials in memory and leaves any previously saved connection untouched. Use **Forget saved connection** to remove it separately. There is no plaintext fallback. HTTP redirects are disabled and hub requests must remain on the configured origin.

The shared watcher reads a fresh snapshot before every SignalR subscription. The hub confirms unchanged status every ten seconds. A lost stream clears the live projection and retries with backoff up to 30 seconds. Authentication and certificate failures require intervention. The watcher never replays mutations. Unconfirmed starts and cancellations remain visible even if the device is offline.

Only a new recipe starts with a suggested fermentation stage. An existing recipe can remain unscheduled, and an empty draft profile can be saved. Preflight and start both require published stages. Search compares names using ordinal case-insensitive matching before paging on either provider.

## Run history · BIOT-025

Open **History** as a reader or operator. Choose a batch and controller to inspect the job outcome, stage boundaries and event reasons. The live dashboard continues to use SignalR. History is a snapshot of stored data and never contacts the device.

Each day starts at the job creation time plus a multiple of 24 hours. Timestamps use UTC. Raw pages show up to 100 readings. Missing values break the corresponding line, as do gaps over 30 seconds. For a full day choose **Show 5-minute means**. Empty buckets leave gaps. Finished runs exclude readings after the reported finish, even when the device continues to report that job ID. Events page independently in groups of 25 and survive reading retention.

**Export this view as CSV** downloads the current raw page or the selected day's means on the web and opens the share sheet on MAUI. Exports use invariant decimals, UTC timestamps and blank fields for missing values. On an active run the website reads the latest data at download time.

To enable **Open Aspire diagnostics**, configure the API with \`Diagnostics__DashboardUrl\` set to the HTTPS origin of an independently authenticated dashboard, for example \`https://localhost:18888/\` for local development. Use a trusted address reachable by each client. Credentials, paths beyond the root, queries and fragments are rejected. Only operators receive the link. BrewIoT credentials are never forwarded.

## Verification

Build `BrewIoT.Server.slnf`, then run `dotnet test tests/BrewIoT.Contracts.Tests`, `python3 scripts/smoke-sessions.py`, `python3 scripts/preview.py --test` and the API and Aspire smoke suites. The HTTPS test uses an existing trusted localhost development certificate on macOS and a disposable test certificate scoped to child processes on Linux. It checks both roles, rejected credentials and certificate, anti-forgery, logout and a stream through API restart.

Run the web frontend from published output in Production. For example, run `dotnet publish server/BrewIoT.Server.Web -c Debug -o /tmp/brewiot-web` and start the DLL from that directory with the configured HTTPS API. A build directory alone can return 404 for compressed CSS and JavaScript. The HTTPS smoke test publishes the site and checks the linked assets with browser compression enabled.

### M5 walkthrough · 1 January 2027

The published website and Mac Catalyst debug app used one HTTPS API, SQLite, mutual TLS Mosquitto and a simulated controller at 4× speed. Both directions of start, pause, resume and cancellation showed live acknowledgements and zero output on pause and cancellation. Both histories showed matching UTC stage times. The web CSV downloaded and the native share sheet opened. The Mac client displayed the acknowledged policy. A two-stage Mac draft edited in the browser rejected a stale Mac save and reloaded with the web changes. The separately authenticated Aspire dashboard showed device reports and MQTT receive traces.

This ad-hoc Mac build could authenticate but could not write to SecureStorage. Verify saving, restoring and clearing credentials with a provisioned build before release. The walkthrough used session-only sign-in.

The current build matrix covers Android, iOS, Mac Catalyst and Windows. Confirm release targets before packaging. Native secure storage, sign-out and foreground/background reconnection require runtime checks on each selected OS. CI builds alone do not verify that behaviour.
