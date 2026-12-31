# Web and MAUI sessions · BIOT-021

M5 starts from M4 commit `bd4c3b0`. Both clients use [OperatorConnection](../shared/BrewIoT.Shared.Models/V1/OperatorConnection.cs), the [versioned HTTP client](OPERATOR-API.md) and the authenticated [SignalR stream](MONITORING.md). Neither needs broker or database credentials.

## Connecting

1. Configure distinct, randomly generated reader and operator tokens in protected configuration. Under Aspire use AppHost secrets `Parameters:monitor-reader` and `Parameters:job-operator`. For standalone API hosting use `Authentication__ReaderToken` and `Authentication__OperatorToken`. Use 32 random bytes encoded as hexadecimal per token. Keep the dashboard separate and private.
2. Run the HTTPS profile of the [development stack](ASPIRE.md). Aspire supplies the HTTPS API origin to the website. For standalone web hosting set `Operator__Api` to an HTTPS origin such as `https://brew.local:7207`. The hostname must match a trusted certificate. Configure HTTPS on the website too. The diagnostic HTTP launch profile cannot serve authenticated pages.
3. Open the HTTPS website and enter a token. On MAUI enter the reachable API origin and token together. A physical phone needs a LAN hostname and trust chain valid on the phone. Localhost on the phone points to the phone itself.
4. Select a controller to see its current status. Reader and Operator can monitor. Legacy Recipes and Devices tabs require Operator while the v1 screens are being built. The controller picker loads the first 100 devices. The disposable recipe preview is still separate.

## Session behaviour

The API checks each credential and exposes `GET /api/v1/session` with `canOperate`. A client role controls navigation only. The server authorises operations. All legacy controller endpoints now require Operator. Existing integrations using anonymous legacy calls must supply credentials. Plain HTTP API authentication is disabled by default. Only the isolated development harnesses opt into `Authentication__AllowLoopbackHttp` on loopback.

The website verifies the token and stores it in a bounded, in-process session. A Secure, HttpOnly, SameSite Strict cookie identifies the session. Sign out, expiry after 30 minutes, cache eviction or a web restart requires sign-in again. Razor form POSTs use anti-forgery validation. The website relays status to the browser via same-origin server-sent events. Browser scripts receive no API token.

MAUI saves the validated HTTPS origin and token together in platform SecureStorage. It checks the saved pair at launch. Editing the address clears the token input. Sign out removes the pair. There is no plaintext fallback. HTTP redirects are disabled and hub requests must remain on the configured origin.

The shared watcher reads a fresh snapshot before every SignalR subscription. The hub confirms unchanged status every ten seconds. A lost stream clears the live projection and retries with backoff up to 30 seconds. Authentication and certificate failures require intervention. The watcher never replays mutations. Unconfirmed starts and cancellations remain visible even if the device is offline.

## Verification

Build `BrewIoT.Server.slnf`, then run `dotnet test tests/BrewIoT.Contracts.Tests`, `python3 scripts/smoke-sessions.py`, `python3 scripts/preview.py --test` and the API and Aspire smoke suites. The HTTPS test uses an existing trusted localhost development certificate on macOS and a disposable test certificate scoped to child processes on Linux. It checks both roles, rejected credentials and certificate, anti-forgery, logout and a stream through API restart.

The current build matrix covers Android, iOS, Mac Catalyst and Windows. Confirm release targets before packaging. Native secure storage, sign-out and foreground/background reconnection require runtime checks on each selected OS. CI builds alone do not verify that behaviour.
