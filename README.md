# BrewIoT

![logo](https://github.com/user-attachments/assets/9db04f21-6970-43cb-b957-a47754ca8aa9)

This repository covers an attempt to build a fully working home brew operation. It mainly focuses on the temperature control aspect but will likely expand to cover more of the process.

## Run the development stack

See [local Aspire setup](docs/ASPIRE.md) for the website, API, SQLite or PostgreSQL, mutual TLS Mosquitto broker, dashboard and recovery checks.

See [client sign-in and live status](docs/CLIENT-SESSIONS.md) for HTTPS configuration, reader and operator access, and MAUI secure storage.

## Try the local recipe workspace

From the checkout root with the pinned .NET SDK and Python 3, run

```sh
dotnet build BrewIoT.Server.slnf
python3 scripts/preview.py
```

Open the printed loopback URL. For the full editor, follow the recipe editor link or visit `/Workspace/Recipes` on the same port. Open a draft and choose **+ Add stage** below the last stage. Enter a target in °C and a hold such as `2d 12h`. Use **Update timeline** to preview and **Save draft** to persist changes. Publish the saved revision to create or select a linked batch.

The original workspace also supports quick edits. Select a sample recipe, edit a draft's hold times and temperatures, then publish or start a new revision. New recipes begin with one editable stage. The chart shows planned holds only. No controllers, broker or real brewing data are involved.

The script starts a development-only Razor page and a separate API with temporary SQLite data and an ephemeral operator token. It is a single-user demo for a trusted workstation. Anyone with access to the local page can edit the sample recipes. Stop with Ctrl+C to discard the workspace. Use `python3 scripts/preview.py --test` for the form and API smoke suite. For authenticated access see [client sessions](docs/CLIENT-SESSIONS.md).

## Structure

The codebase is broken down into the following sections

### `client`

This provides a .NET MAUI based client application that can connect to the server side web API.

### `device`

This provides both Meadow and Raspberry Pi based solutions as well as any common code that can be shared between them.

### `server`

This provides an ASP.NET Core website, web API and Aspire dashboard.

## Resources

Some helpful resources.

### PID Tuning

[PID Tuner](https://pidtuner.github.io/#/)

## Building the current checkout

Use the SDK in [global.json](global.json). The post-audit upgrade targets .NET 11 STS for the server, Pi and MAUI. This supersedes the original .NET 10 LTS target at the owner's request for the latest stable release. Shared.Models and Device.Api remain on .NET Standard 2.1.

Build independent targets from the repository root. The server filter includes AppHost, API, Web, Data, ServiceDefaults and Shared.Models. Aspire 17 uses project paths, so building AppHost alone no longer builds the API and website.

```sh
dotnet build BrewIoT.Server.slnf
python3 scripts/smoke-api.py
dotnet build device/BrewIoT.Device.Pi -r linux-arm64
```

The smoke test uses the Debug API, creates a temporary SQLite database and checks empty lists and legacy device, recipe, reading and job round trips over loopback. Normal API startup applies migrations to `ConnectionStrings__BrewDb`, defaulting to SQLite `app.db` outside containers. See [database setup and recovery](docs/DATABASE.md) for optional PostgreSQL, offline import and backup verification.

The Pi command only cross-compiles. Do not use the current controller with physical loads. Hardware configuration, startup registration and safety commissioning remain outstanding.

## MAUI

Use MAUI 11 with workload set `11.0.101.1` and matching native tools. For example, `dotnet workload install maui-ios --version 11.0.101.1` pairs with Xcode 27.2. Select a single framework when restoring on an agent with only one platform workload. See [CI](.github/workflows/build.yml) for the complete matrix.

```sh
dotnet build client/BrewIoT.Client -p:BrewIoTClientTarget=net11.0-ios -f net11.0-ios
dotnet build client/BrewIoT.Client -p:BrewIoTClientTarget=net11.0-maccatalyst -f net11.0-maccatalyst
dotnet build client/BrewIoT.Client -p:BrewIoTClientTarget=net11.0-android -f net11.0-android
dotnet build client/BrewIoT.Client -p:BrewIoTClientTarget=net11.0-windows10.0.19041.0 -f net11.0-windows10.0.19041.0
```

Use Xcode 27.2 for the tested Apple workload. The minimum iOS version is 15 and Mac Catalyst is 17. Android targets API 37.0 with minimum API 24. Use JDK 21. If discovery finds an older JDK, pass `-p:JavaSdkDirectory="$JAVA_HOME" -p:AndroidSdkDirectory="$ANDROID_HOME"` with the appropriate local paths.

## Upgrade evidence and limits

At base bd80ccf, the server rebuild, SQLite smoke test, Pi linux-arm64 cross-build, Device.Api, iOS simulator and Mac Catalyst Debug builds passed on macOS ARM64. Server nullable warnings and MAUI deprecation warnings remain. Android restore passed, but local builds stalled in _ResolveXamarinAndroidTools after detecting JDK 21 and were stopped. [GitHub Actions](https://github.com/bijington/BrewIoT/actions/runs/52775703529) at `900e69d` verified the Linux server build and SQLite smoke test, Linux ARM64 Pi cross-build and MAUI builds for Android, iOS, Mac Catalyst and Windows. The Apple jobs use the dedicated xcode-27 image with Xcode 27.2. No native launch, hardware or deployment was verified. Run `dotnet test tests/BrewIoT.Contracts.Tests` for the [BIOT-006 contracts](docs/CONTRACTS.md).

```sh
dotnet list BrewIoT.sln package --outdated --no-restore --source https://api.nuget.org/v3/index.json
dotnet list BrewIoT.sln package --vulnerable --include-transitive --no-restore
```

Run the reports after restoring the relevant projects. The upgrade scan found no newer direct packages or reported vulnerabilities outside Meadow. AppHost pins YamlDotNet 18.1.2 to address a transitive advisory.

Meadow remains a separate P1 target. Both the pinned SDK 1.1.0/packages 2.3.0 and an isolated SDK 2.0.0/packages 2.5.0 trial failed with CS0246. Pt100Controller and TemperatureController reference Max31865TemperatureSensor while the driver declares Max31865 and requires explicit wiring, resistor and filter settings. The driver also fails to assign the reference resistor field. Resolve this with verified hardware settings and address the transitive YamlDotNet 13.0.1 advisory (GHSA-r5w3-c3gf-w53h) before deployment. Keep local wifi.config.yaml out of Git. A placeholder example is provided.
