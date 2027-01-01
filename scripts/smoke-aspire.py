"""Run the local M3 AppHost in isolation, then exercise broker and API outages."""
import json
from contextlib import contextmanager
import secrets
import operator_smoke
from monitor_smoke import Monitor, metric_receiver
import os
from pathlib import Path
import shutil
import sqlite3
import socket
import ssl
import subprocess
import sys
import traceback
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
import xml.etree.ElementTree as xml
import zipfile

project = Path(__file__).resolve().parents[1] / "server/BrewIoT.Server.AppHost"
app = project / "bin/Debug/net11.0/BrewIoT.Server.AppHost.dll"
cli = os.getenv("ASPIRE_CLI") or shutil.which("aspire")
if not cli or not app.exists():
    raise SystemExit("Build BrewIoT.Server.slnf and set ASPIRE_CLI to the Aspire 17 CLI executable.")


def report_failure(kind, error, trace):
    # Public CI annotations must never contain AppHost logs, CLI output or configuration.
    frames = [f for f in traceback.extract_tb(trace) if f.filename == __file__]
    where = " > ".join(f"{f.name}:{f.lineno}" for f in frames)
    detail = ""
    if type(error) is RuntimeError:
        detail = str(error)
    elif isinstance(error, ssl.SSLError):
        detail = str(error.reason)
    if "host" in globals() and host.poll() is not None and not host.returncode == 0:
        detail += f" AppHost exit {host.returncode}"
    print(f"::error::Aspire smoke {kind.__name__} at {where} {detail}", flush=True)
    sys.__excepthook__(kind, error, trace)


if os.environ.get("GITHUB_ACTIONS") == "true":
    sys.excepthook = report_failure


def aspire(*args, optional=False):
    result = subprocess.run([cli, *args, "--apphost", str(project / "BrewIoT.Server.AppHost.csproj"),
                             "--non-interactive"], cwd=project, capture_output=True, text=True, timeout=45)
    if result.returncode:
        if optional:
            return None
        raise RuntimeError(f"Aspire {args[0]} failed with exit code {result.returncode}")
    return result.stdout


def resources():
    description = aspire("describe", "--format", "Json", optional=True)
    if not description:
        return {}
    return {r["displayName"]: r for r in json.loads(description)["resources"]}


def wait_for(check, label, timeout=75):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if host.poll() is not None:
            raise RuntimeError("AppHost exited before " + label)
        if check():
            return
        time.sleep(1)
    raise RuntimeError("Timed out waiting for " + label)


def endpoint(resource, name):
    url = next(item["url"] for item in resource["urls"] if item["name"] == name)
    if urllib.parse.urlsplit(url).hostname not in ("localhost", "127.0.0.1", "::1"):
        raise RuntimeError("Expected loopback endpoint")
    return url


def status(url):
    try:
        with urllib.request.urlopen(url, timeout=8) as response:
            return response.status
    except urllib.error.HTTPError as error:
        return error.code
    except (urllib.error.URLError, TimeoutError):
        return None


def reject_anonymous(broker, ca):
    address = urllib.parse.urlsplit(broker)
    context = ssl.create_default_context(cafile=str(ca))
    # TLS 1.2 exposes the missing-client-certificate alert during the handshake.
    context.maximum_version = ssl.TLSVersion.TLSv1_2
    with socket.create_connection((address.hostname, address.port), timeout=5) as sock:
        try:
            with context.wrap_socket(sock, server_hostname=address.hostname):
                raise RuntimeError("Broker accepted a connection without a client certificate")
        except ssl.SSLError as error:
            if "ALERT_HANDSHAKE_FAILURE" not in error.reason and "ALERT_BAD_CERTIFICATE" not in error.reason:
                raise


reader = secrets.token_hex(32)
operator = secrets.token_hex(32)
device_ids = ",".join(str(uuid.uuid4()) for _ in range(4))
contracts = project.parents[1] / "tests/BrewIoT.Contracts.Tests"


def check_wire(phase, broker, root):
    method = {"retry": "LostAcknowledgementIsReplayed", "dispatch": "DispatchFromPrivateOutbox", "echo": "AuthenticatedApiEchoesOnlyValidHeartbeats", "isolation": "TopicIsolationLastWillAndCleanReconnect"}[phase]
    env = dict(os.environ, BREWIOT_MQTT_PHASE=phase, BREWIOT_MQTT_ENDPOINT=broker,
               BREWIOT_MQTT_ROOT=str(root), BREWIOT_MQTT_IDS=device_ids)
    with tempfile.TemporaryDirectory(prefix="mqtt-test-") as output:
        result = subprocess.run(["dotnet", "test", str(contracts), "--no-build", "--filter", "FullyQualifiedName~" + method,
                                 "--logger", "trx;LogFileName=broker.trx", "--results-directory", output], env=env, timeout=60)
        if result.returncode:
            raise RuntimeError(f"MQTT {phase} contract test failed")
        report = Path(output) / "broker.trx"
        outcomes = [row.get("outcome") for row in xml.parse(report).iterfind(".//{*}UnitTestResult")]
    if outcomes != ["Passed"]:
        raise RuntimeError(f"MQTT {phase} contract test did not execute")


def verify_jobs(api, device, folder):
    call = operator_smoke.requests(api, operator)
    step = dict(order=1, name="Primary", phase="fermentation", targetC=19, toleranceC=2,
                controlMode="auto", timingMode="fromStageStart", durationSeconds=40, stabilisationSeconds=0)
    profile = dict(name="Two stages", steps=[step, dict(step, order=2, name="Rest", targetC=20, durationSeconds=12)])
    draft = call("POST", "recipes", dict(name="Job smoke", profile=profile), 201)
    path = "versions/" + draft["id"]
    token = call("POST", path + "/publish", dict(concurrencyToken=draft["concurrencyToken"]))

    def start():
        batch = call("POST", "batches", dict(recipeVersionId=draft["id"], batchName="Run"), 201)
        request = dict(deviceId=device, batchId=batch["id"])
        call("POST", "jobs", request, 403, reader)
        call("POST", "jobs/preflight?expectedPolicy=2", request, 403, reader)
        call("POST", "jobs/preflight?expectedPolicy=2", request, 204)
        call("POST", "jobs?expectedPolicy=3", request, 409)
        job = call("POST", "jobs?expectedPolicy=2", request, 202)
        call("POST", "jobs", request, 409)
        url = "jobs/" + job["id"]
        wait_for(lambda: call("GET", url).get("reportedState") == "running", "running simulator", 20)
        assert call("GET", url, token=reader)["acceptedUtc"]
        live = call("GET", "devices/" + device + "/snapshot")
        assert live["requestedState"] == "running"
        assert live["report"]["stagePhase"] == "holding"
        assert live["run"]["stage"] == "Primary" and live["run"]["durationSeconds"] == 40
        assert live["run"]["command"]["acknowledgedUtc"] and live["run"]["command"]["status"] == "accepted"
        return url

    url = start()
    call("POST", url + "/pause", status=403, token=reader)
    call("POST", url + "/pause", status=202)
    wait_for(lambda: call("GET", url)["reportedState"] == "paused", "pause", 15)
    new = call("POST", path + "/draft", dict(token, name="Later"), 201)
    changed = new["content"]["profile"]
    changed["steps"][0]["targetC"] = 25
    call("PUT", "versions/" + new["id"] + "/profile",
         dict(concurrencyToken=new["concurrencyToken"], profile=changed))
    call("POST", url + "/resume", status=202)
    wait_for(lambda: call("GET", url)["reportedState"] == "completed", "multi-stage completion", 35)
    job = call("GET", url)
    assert job["recipeVersionId"] == draft["id"] and job["finishedUtc"]
    assert [stage["status"] for stage in job["stages"]] == ["completed", "completed"]
    assert {"paused", "holding", "completed"} <= {e["eventType"] for e in call("GET", url + "/events")}
    assert call("GET", "devices/" + device + "/snapshot")["latest"]["jobId"] == job["id"]

    url = start()
    before = call("GET", "devices/" + device + "/snapshot")["report"]
    (folder / "stop-simulator.restart").touch()
    wait_for(lambda: call("GET", url)["reportedState"] == "paused", "restart recovery", 20)
    after = call("GET", "devices/" + device + "/snapshot")["report"]
    assert after["bootId"] != before["bootId"] and after["jobId"] == before["jobId"]
    call("POST", url + "/resume", status=202)
    wait_for(lambda: call("GET", url)["reportedState"] == "running", "explicit recovery", 15)
    call("POST", url + "/cancel", status=202)
    wait_for(lambda: call("GET", url)["reportedState"] == "cancelled", "cancel", 15)
    url = start()
    marker = folder / "stop-simulator.fault"
    marker.touch()
    wait_for(lambda: call("GET", url)["reportedState"] == "faulted", "fault", 15)
    call("POST", url + "/reset-fault", status=202)
    wait_for(lambda: call("GET", url)["latestCommand"]["status"] == "rejected", "unsafe reset rejected", 15)
    marker.unlink()
    call("POST", url + "/reset-fault", status=202)
    wait_for(lambda: call("GET", "devices/" + device + "/snapshot")["report"]["status"] == "idle", "reset", 15)
    assert call("GET", url)["reportedState"] == "faulted"
    print("Authenticated simulated jobs, edit isolation, controls and fault recovery passed", flush=True)


@contextmanager
def persistent_device(broker, root, folder):
    stop = folder / "stop-simulator"
    env = dict(os.environ, BREWIOT_MQTT_PHASE="simulator", BREWIOT_MQTT_ENDPOINT=broker,
               BREWIOT_MQTT_ROOT=str(root), BREWIOT_MQTT_IDS=device_ids, BREWIOT_MQTT_STOP=str(stop))
    with subprocess.Popen(["dotnet", "test", str(contracts), "--no-build", "--filter",
                           "FullyQualifiedName~SimulatorPublishesReports"], env=env) as worker:
        try:
            yield
        finally:
            stop.touch()
            try:
                code = worker.wait(timeout=20)
            except subprocess.TimeoutExpired:
                worker.terminate()
                raise
            if code:
                raise RuntimeError("Persistent device test failed")


def check_stack(folder):
    def ready():
        current = resources()
        return all(current.get(name, {}).get("healthStatus") == "Healthy"
                   for name in ["apiservice", "webfrontend", "mosquitto", "BrewDb"])

    wait_for(ready, "healthy AppHost resources", 180)
    initial = resources()
    api = endpoint(initial["apiservice"], "http")
    web = endpoint(initial["webfrontend"], "http")
    mqtt = endpoint(initial["mosquitto"], "mqtts")
    settings = initial["apiservice"]["environment"]
    # Never stop a resource from an existing user's AppHost.
    if str(folder / "brewiot.db") not in settings["ConnectionStrings__BrewDb"]:
        raise RuntimeError("Unexpected database. Refusing resource commands.")
    if any(name.startswith("Broker__") for name in initial["webfrontend"]["environment"]):
        raise RuntimeError("Web received broker configuration")
    certs = Path(settings["Broker__Certificates"])
    reject_anonymous(mqtt, certs / "ca.pem")
    print("AppHost ready, mutual TLS enforced", flush=True)

    check_wire("echo", mqtt, certs.parent)
    database = folder / "brewiot.db"
    fixture = dict(os.environ, BREWIOT_SMOKE_DB=str(database), BREWIOT_SMOKE_ID=device_ids.split(",")[0],
                   BREWIOT_SMOKE_SIMULATOR=device_ids.split(",")[2])
    subprocess.run(["dotnet", "test", str(contracts.parent / "BrewIoT.Recipes.Tests"),
                    "--filter", "FullyQualifiedName~SeedPrivateBrokerRun"], env=fixture, check=True, timeout=90)
    monitor = Monitor(api, reader, device_ids.split(",")[0])
    initial_snapshot = monitor.snapshot(lambda s: True)
    assert not initial_snapshot["online"] and initial_snapshot["report"] is None
    check_wire("dispatch", mqtt, certs.parent)

    def projected():
        with sqlite3.connect(database) as db:
            return (db.execute("SELECT Status FROM OutboxCommand").fetchall() == [("Accepted",)]
                    and db.execute("SELECT ReportedState FROM ControllerJob").fetchall() == [("Running",)]
                    and db.execute("SELECT COUNT(*) FROM JobEvent").fetchone() == (1,)
                    and db.execute("SELECT COUNT(*) FROM ControllerReading").fetchone() == (1,))

    wait_for(projected, "durable command, event, state and telemetry ingestion")
    running = monitor.snapshot(lambda s: s["online"] and s.get("latest") and
                               (s.get("report") or {}).get("status") == "running")
    monitor.verify_history(running)
    monitor.close()
    print("SignalR initial snapshot, live transition and history passed", flush=True)
    print("Private outbox dispatch and duplicate delivery passed", flush=True)
    def correlated():
        archive = folder / "devices.zip"
        archive.unlink(missing_ok=True)
        aspire("export", "--output", str(archive))
        with sqlite3.connect(database) as db:
            command = db.execute("SELECT CommandId FROM OutboxCommand").fetchone()[0].lower()
        with zipfile.ZipFile(archive) as data:
            for category in ("structuredlogs", "traces"):
                name = f"{category}/apiservice.json"
                if name not in data.namelist():
                    return False
                content = data.read(name).decode().lower()
                if reader in content or operator in content:
                    raise RuntimeError("Reader credential appeared in diagnostics")
                if not all(value in content for value in (command, running["activeJobId"], running["deviceId"])):
                    return False
            return True

    wait_for(correlated, "device identifiers in Aspire")
    if not metrics_received.wait(15):
        raise RuntimeError("Missing OTLP counters or lag histogram")
    print("Device log, trace and metric export passed", flush=True)
    with persistent_device(mqtt, certs.parent, folder):
        simulator = Monitor(api, reader, device_ids.split(",")[2])
        snapshot = simulator.snapshot(lambda s: s["online"] and s["report"] and s["latest"] and
                                      s["report"]["policyRevision"] == 2)
        policy = json.loads(simulator.request(f"devices/{simulator.device}/policy"))
        assert policy["revisionNumber"] == policy["lastAcknowledgedRevision"] == snapshot["report"]["policyRevision"]
        assert policy["commandStatus"] == "accepted"
        details = json.loads(simulator.request(f"devices/{simulator.device}"))
        assert details["capabilities"]["platform"] == "Simulator"
        assert details["capabilities"]["minimumC"] < details["capabilities"]["maximumC"]
        assert policy["acknowledgedUtc"] and policy["lossMode"] == "continue"
        assert snapshot["report"]["status"] == "idle" and abs(snapshot["latest"]["liquidC"] - 19) < 0.1
        assert snapshot["latest"]["bootId"] == snapshot["report"]["bootId"]
        with sqlite3.connect(database) as db:
            assert db.execute("SELECT RevisionNumber FROM DevicePolicy WHERE DeviceId = ? AND AcknowledgedUtc IS NOT NULL",
                              (snapshot["deviceId"].upper(),)).fetchall() == [(2,)]
            capabilities = json.loads(db.execute("SELECT CapabilitiesJson FROM Controller WHERE Id = ?",
                                                 (snapshot["deviceId"].upper(),)).fetchone()[0])
        assert capabilities["platform"] == "Simulator" and capabilities["deviceId"] == snapshot["deviceId"]
        simulator.close()
        verify_jobs(api, simulator.device, folder)
        snapshot = json.loads(simulator.request(f"devices/{simulator.device}/snapshot"))
        print("Registered simulator capabilities, state and reading passed", flush=True)
        for resource, downstream in [("mosquitto", api), ("apiservice", web)]:
            aspire("resource", resource, "stop")
            try:
                wait_for(lambda: status(downstream + "/health") == 503, resource + " outage detection")
                if status(downstream + "/alive") != 200:
                    raise RuntimeError("Dependency failure affected process liveness")
                if resource == "apiservice":
                    check_wire("isolation", mqtt, certs.parent)
                    check_wire("retry", mqtt, certs.parent)
            finally:
                aspire("resource", resource, "start")
            wait_for(lambda: status(api + "/health") == status(web + "/health") == 200, resource + " recovery")
            if status(web + "/Recipes") != 403:
                raise RuntimeError("Plain HTTP must not expose operator pages")
            monitor = Monitor(api, reader, device_ids.split(",")[0])
            assert json.loads(monitor.request("recipes")), "Seeded recipe missing after recovery"
            offline = monitor.snapshot(lambda s: True)
            assert not offline["online"] and offline["report"] is None
            monitor.verify_history(offline)
            check_wire("echo", mqtt, certs.parent)
            monitor.snapshot(lambda s: s["online"] and s["report"] is None)
            monitor.close()
            simulator = Monitor(api, reader, device_ids.split(",")[2])
            recovered = simulator.snapshot(lambda s: s["online"] and s["report"] and s["latest"] and
                                           s["latest"]["sequence"] > snapshot["latest"]["sequence"])
            assert recovered["report"]["bootId"] == snapshot["report"]["bootId"]
            assert recovered["report"]["sequence"] > snapshot["report"]["sequence"]
            snapshot = recovered
            simulator.close()
            print(resource + " recovery passed", flush=True)

        # Give the isolated HTTPS test host exclusive use of this simulator's broker identity and database.
        aspire("resource", "apiservice", "stop")
        try:
            wait_for(lambda: status(web + "/health") == 503, "test API stopped")
            subprocess.run([sys.executable, str(Path(__file__).with_name("smoke-sessions.py")),
                            "--jobs", str(database), mqtt, str(certs), simulator.device], check=True, timeout=125)
        finally:
            aspire("resource", "apiservice", "start")
        wait_for(lambda: status(api + "/health") == status(web + "/health") == 200, "API restored")

    def telemetry():
        archive = folder / "diagnostics.zip"
        archive.unlink(missing_ok=True)
        aspire("export", "--output", str(archive))
        with zipfile.ZipFile(archive) as data:
            for service in ("apiservice", "webfrontend"):
                for category, key in (("structuredlogs", "resourceLogs"), ("traces", "resourceSpans")):
                    name = f"{category}/{service}.json"
                    if name not in data.namelist() or not json.loads(data.read(name))[key]:
                        return False
        return True

    wait_for(telemetry, "dashboard logs and traces")
    print("Web and API dashboard logs and traces verified", flush=True)
    return certs


if resources():
    raise SystemExit("Stop this checkout's AppHost before running the isolated smoke test.")
subprocess.run(["dotnet", "build", str(contracts), "--nologo"], check=True, timeout=120)
with tempfile.TemporaryDirectory(prefix="brewiot-aspire-") as temp, metric_receiver(reader) as (port, metrics_received):
    directory = Path(temp)
    env = dict(os.environ, Broker__Devices=device_ids, Database__Directory=temp, Database__Provider="Sqlite", DOTNET_ENVIRONMENT="Development",
               ASPNETCORE_ENVIRONMENT="Development", DOTNET_LAUNCH_PROFILE="http", ASPNETCORE_URLS="http://localhost:15171",
               DOTNET_DASHBOARD_OTLP_ENDPOINT_URL="http://localhost:19237",
               DOTNET_RESOURCE_SERVICE_ENDPOINT_URL="http://localhost:20034", ASPIRE_ALLOW_UNSECURED_TRANSPORT="true")
    env["Smoke__MetricsPort"] = str(port)
    env["Parameters__monitor-reader"] = reader
    env["Parameters__job-operator"] = operator
    # Use the loopback HTTP development profile without changing OS certificate trust.
    with (directory / "apphost.log").open("w") as output:
        host = subprocess.Popen(["dotnet", str(app)], cwd=project, env=env, stdout=output, stderr=subprocess.STDOUT)
        try:
            client_directory = check_stack(directory)
        except Exception:
            if os.getenv("GITHUB_ACTIONS") == "true":
                import re
                kinds = re.findall(r"\b[\w.]+Exception\b", (directory / "apphost.log").read_text())
                if kinds:
                    print("::error::AppHost diagnostic types " + ", ".join(sorted(set(kinds)))[:400])
            raise
        finally:
            host.terminate()
            host.wait(timeout=45)
        if client_directory.exists():
            raise RuntimeError("Development certificates survived normal shutdown")
