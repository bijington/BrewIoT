"""Exercise the protected web session and shared HTTP/SignalR client over local TLS."""
from contextlib import contextmanager
from http.cookiejar import CookieJar
from html.parser import HTMLParser
import json
import os
from pathlib import Path
import re
import secrets
import socket
import ssl
import subprocess
import sys
import tempfile
import time
import traceback
import urllib.error
import urllib.parse
import urllib.request

root = Path(__file__).resolve().parents[1]


def report_failure(kind, error, trace):
    # Public annotations contain only source locations. Never include tokens, HTTP bodies or child process arguments.
    frames = [f for f in traceback.extract_tb(trace) if f.filename == __file__]
    where = " > ".join(f"{f.name}:{f.lineno}" for f in frames)
    print(f"::error::Session smoke {kind.__name__} at {where}", flush=True)
    sys.__excepthook__(kind, error, trace)


if os.environ.get("GITHUB_ACTIONS") == "true":
    sys.excepthook = report_failure


def origin():
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        return "https://localhost:" + str(listener.getsockname()[1])


@contextmanager
def serve(name, url, **settings):
    project = root / "server" / ("BrewIoT.Server." + name)
    dll = project / "bin/Debug/net11.0" / (project.name + ".dll")
    if name == "Web":
        # Production resolves compressed assets from the publish directory.
        output = folder / "published"
        if not output.exists():
            subprocess.run(["dotnet", "publish", str(project), "-c", "Debug", "--no-build",
                            "-o", str(output)], check=True, timeout=60)
        project, dll = output, output / dll.name
    env = dict(environment, ASPNETCORE_URLS=url.replace("localhost", "127.0.0.1"), **settings)
    log = folder / (name + ".log")
    with log.open("w") as output, subprocess.Popen(["dotnet", str(dll)], cwd=project, env=env,
                                                   stdout=output, stderr=subprocess.STDOUT) as process:
        try:
            for _ in range(200):
                if process.poll() is not None:
                    raise RuntimeError(name + " failed to start")
                if "Now listening on:" in log.read_text():
                    break
                time.sleep(0.1)
            else:
                raise TimeoutError(name)
            yield
        finally:
            process.terminate()
            process.wait(timeout=20)
            assert reader not in log.read_text() and operator not in log.read_text()


def csrf(html):
    return re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', html)[1]


def page(path, fields=None, expected=200):
    data = None if fields is None else urllib.parse.urlencode(fields).encode()
    try:
        response = browser.open(web + path, data=data, timeout=15)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        assert response.status == expected, (path, response.status)
        body = response.read().decode()
        assert reader not in body and operator not in body
        return body


def login(token):
    return page("/SignIn", {"token": token, "__RequestVerificationToken": csrf(page("/SignIn"))})


class EditorFields(HTMLParser):
    def __init__(self, html):
        super().__init__()
        self.values = {}
        self.active = False
        self.feed(html)

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag == "form":
            self.active = attrs.get("id") == "profile"
        if self.active:
            if tag == "input" and "name" in attrs:
                self.values[attrs["name"]] = attrs.get("value", "")
            if tag == "select":
                self.key = attrs["name"]
            if tag == "option" and "selected" in attrs:
                self.values[self.key] = attrs["value"]

    def handle_endtag(self, tag):
        if tag == "form":
            self.active = False


def shared_test(test, **settings):
    child = dict(environment, BREWIOT_EDITOR_API=api, BREWIOT_EDITOR_TOKEN=operator, **settings)
    subprocess.run(["dotnet", "test", str(root / "tests/BrewIoT.Contracts.Tests"), "--no-build",
                    "--filter", "FullyQualifiedName~" + test], env=child, check=True, timeout=60)


def jobs(device):
    def call(path, data=None):
        req = urllib.request.Request(api + "/api/v1/" + path,
            json.dumps(data).encode() if data is not None else None,
            {"Content-Type": "application/json", "Authorization": "Bearer " + operator})
        with browser.open(req, timeout=10) as response:
            return json.load(response)

    def wait_report(state):
        with browser.open(web + "/?handler=Watch&id=" + device, timeout=25) as stream:
            deadline = time.monotonic() + 25
            for line in stream:
                if time.monotonic() > deadline:
                    break
                if line.startswith(b"data: "):
                    view = json.loads(line[6:])
                    if view["State"].split(" · ")[0] == state and (state == "cancelled" or view["JobId"]):
                        return view
        raise AssertionError("No live " + state)

    assert "Signed in as operator" in login(operator)
    deadline = time.monotonic() + 30
    while True:
        snapshot = call(f"devices/{device}/snapshot")
        if snapshot["online"] and snapshot["report"] and not snapshot.get("activeJobId"):
            break
        if time.monotonic() > deadline:
            raise TimeoutError("No fresh simulator state")
        time.sleep(0.5)

    manual = call("recipes", dict(name="No stages"))
    call("versions/" + manual["id"] + "/publish", dict(concurrencyToken=manual["concurrencyToken"]))
    planned = call("batches", dict(recipeVersionId=manual["id"], batchName="Manual"))
    for route in ["jobs/preflight?expectedPolicy=2", "jobs?expectedPolicy=2"]:
        try:
            call(route, dict(deviceId=device, batchId=planned["id"]))
            raise AssertionError("Unscheduled job allowed")
        except urllib.error.HTTPError as error:
            assert error.code == 422

    step = dict(order=1, name="Main", phase="fermentation", targetC=19, toleranceC=2,
                controlMode="auto", timingMode="fromStageStart", durationSeconds=1200, stabilisationSeconds=0)
    draft = call("recipes", dict(name="Cross client", profile=dict(name="Ale", steps=[step])))
    call("versions/" + draft["id"] + "/publish", dict(concurrencyToken=draft["concurrencyToken"]))
    for native_start in [True, False]:
        batch = call("batches", dict(recipeVersionId=draft["id"], batchName="Cross client"))["id"]

        def native(action):
            shared_test("SharedControlsExchangeWithRazor", BREWIOT_RUN_DEVICE=device,
                        BREWIOT_RUN_BATCH=batch, BREWIOT_RUN_ACTION=action)

        def submit(command, **fields):
            return page("/", dict(device=device, batch=batch, command=command,
                                  __RequestVerificationToken=csrf(page("/")), **fields))

        if native_start:
            native("start")
        else:
            review = submit("check")
            assert "Confirm start" in review and "Main" in review
            policy = re.search(r'name="policy" value="(\d+)"', review)[1]
            assert "Request submitted" in submit("start", policy=policy)
        view = wait_report("running")
        assert view["Pause"] and view["Batch"] == "Cross client"
        job = view["JobId"]
        if native_start:
            submit("pause", job=job)
        else:
            native("pause")
        assert wait_report("paused")["Resume"]
        if native_start:
            native("resume")
        else:
            submit("resume", job=job)
        assert wait_report("running")["Cancel"]
        if native_start:
            native("cancel")
        else:
            submit("cancel", job=job)
        assert not wait_report("cancelled")["Cancel"]
        assert "Cross client" in page("/History")
        detail = "/History?jobId=" + job
        assert "cancelled" in page(detail)
        # Cancellation can arrive before DispatchWorker drains the last queued samples.
        # Require an unchanged export across a full one-second sweep before comparing clients.
        csv = page(detail + "&csv=true")
        for _ in range(4):
            time.sleep(1.1)
            current = page(detail + "&csv=true")
            if current == csv:
                break
            csv = current
        else:
            raise AssertionError("Cancelled job history did not settle")
        assert csv.startswith("job_id,stage_id,sampled_utc")
        assert page(detail + "&averages=true&csv=true").startswith("job_id,from_utc")
        shared_test("HistoryMatchesRazor", BREWIOT_HISTORY_JOB=job, BREWIOT_HISTORY_CSV=csv)
    print("Bidirectional Razor and native client job controls passed", flush=True)


def devices():
    def submit(action, **fields):
        fields["__RequestVerificationToken"] = csrf(page("/Devices"))
        return page("/Devices?handler=" + action, fields)

    def identity(html, name):
        row = next(form for form in html.split("</form>") if f'value="{name}"' in form)
        return dict(id=re.search(r'name="id" value="([^"]+)"', row)[1],
                    Version=re.search(r'name="Version" value="(\d+)"', row)[1])

    listing = submit("Register", Name="Vessel", Platform="Pi", FirmwareVersion="1", ProtocolVersion=1)
    original = identity(listing, "Vessel")
    settings = "/Devices/Settings/" + original["id"]
    initial = page(settings)
    assert "Offline" in initial and "Confirm the default Pause" in initial
    fields = dict(token=re.search(r'name="token" value="([^"]+)"', initial)[1],
                  mode="continue", timeout=30, __RequestVerificationToken=csrf(initial))
    assert "explicitly choose no limit" in page(settings, fields)
    pending = page(settings, dict(fields, maximum=900))
    assert "Requested v2" in pending and "Pending until" in pending and "Acknowledged never" in pending
    assert "Conflict" in page(settings, dict(fields, maximum=900))
    shared_test("SharedPolicyExchangesSettingsWithRazor")
    refreshed = page(settings)
    assert "Requested v3" in refreshed and 'value="45"' in refreshed and 'value="pause" selected' in refreshed
    renamed = submit("Rename", **original, Name="Tank")
    current = identity(renamed, "Tank")
    assert original["id"] == current["id"] and original["Version"] != current["Version"]
    assert "Conflict" in submit("Archive", **original)
    assert identity(page("/Devices"), "Tank") == current
    remaining = submit("Archive", **current)
    assert "Test vessel" in remaining and current["id"] not in remaining


def recipes():
    def fields(body):
        return EditorFields(body).values

    def edit(values, command):
        return page("/Recipes?handler=Edit", dict(values, command=command))

    first = fields(page("/Recipes?create=true"))
    first["Editor.Name"] = "Web amber"
    added = fields(edit(first, "add"))
    added["Editor.Stages[1].Target"] = "14"
    added["Editor.Stages[1].Hold"] = "3d"
    saved = edit(added, "save")
    assert "Draft saved" in saved and "10d planned" in saved
    stale = fields(saved)
    shared_test("SharedEditorExchangesDraftsWithRazor")
    assert "changed or is locked" in edit(stale, "save")
    fresh = fields(page("/Recipes?id=" + stale["Id"]))
    assert fresh["Editor.Stages[0].Target"] == "12.345"
    assert fresh["Editor.Stages[0].Id"] == stale["Editor.Stages[1].Id"]
    library = page("/Recipes?search=Native")
    assert "Native amber" in library and "Web amber" not in library
    native = fields(page(re.search(r'href="(/Recipes\?id=[a-f0-9-]+)"', library)[1]))
    assert native["Editor.Stages[0].Hold"] == "2d 3h 5m 9s"
    native["Editor.Name"] = "Revised amber"
    updated = edit(native, "save")
    native = fields(updated)
    manage = dict(id=native["Id"], token=native["Editor.Token"], __RequestVerificationToken=csrf(updated))
    published = page("/Recipes?handler=Manage", dict(manage, command="publish"))
    assert "Create batch" in published and "Save draft" not in published
    linked = page("/Recipes?handler=Manage", dict(manage, command="batch", batchName="Trial 42"))
    assert "Trial 42" in linked and "Selected" in linked
    print("Razor and shared editor draft exchange, conflict, publication and batch selection passed")


with tempfile.TemporaryDirectory(prefix="brew-session-") as directory:
    folder = Path(directory)
    cert = folder / "localhost.pem"
    environment = dict(os.environ, DOTNET_ENVIRONMENT="Production", ASPNETCORE_ENVIRONMENT="Production")
    if sys.platform == "darwin":
        # Only the public part of an already trusted local development certificate.
        subprocess.run(["dotnet", "dev-certs", "https", "--check", "--trust"], check=True)
        subprocess.run(["dotnet", "dev-certs", "https", "-ep", str(cert), "--format", "PEM"], check=True)
    else:
        key = folder / "localhost.key"
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                        "-subj", "/CN=localhost", "-addext", "subjectAltName=DNS:localhost",
                        "-keyout", str(key), "-out", str(cert)], check=True, stderr=subprocess.PIPE)
        environment.update(SSL_CERT_FILE=str(cert), Kestrel__Certificates__Default__Path=str(cert),
                           Kestrel__Certificates__Default__KeyPath=str(key))
    tls = ssl.create_default_context(cafile=str(cert))
    jar = CookieJar()
    browser = urllib.request.build_opener(urllib.request.HTTPSHandler(context=tls), urllib.request.HTTPCookieProcessor(jar))
    api, web = origin(), origin()
    operator, reader = secrets.token_hex(32), secrets.token_hex(32)
    config = dict(Diagnostics__DashboardUrl="https://localhost:18888/",
                  Authentication__OperatorToken=operator, Authentication__ReaderToken=reader,
                  ConnectionStrings__BrewDb="Data Source=" + str(folder / "data.db"))
    if sys.argv[1:2] == ["--jobs"]:
        database, mqtt, certs, simulator = sys.argv[2:]
        assert Path(database).is_file() and Path(database).parent.name.startswith("brewiot-aspire-")
        config.update(ConnectionStrings__BrewDb="Data Source=" + database, Broker__Endpoint=mqtt,
                      Broker__Certificates=certs)
        with serve("Web", web, Operator__Api=api), serve("ApiService", api, **config):
            jobs(simulator)
        sys.exit(0)
    with serve("Web", web, Operator__Api=api):
        with serve("ApiService", api, **config):
            req = urllib.request.Request(api + "/api/v1/devices",
                json.dumps(dict(name="Test vessel", platform="Sim", firmwareVersion="1", protocolVersion=1)).encode(),
                {"Content-Type": "application/json", "Authorization": "Bearer " + operator})
            with browser.open(req, timeout=15) as response:
                device = json.load(response)["id"]
            assert "Sign in to BrewIoT" in page("/")
            recipe = urllib.request.Request(api + "/api/v1/recipes", json.dumps({"name": "Recovery sample"}).encode(),
                {"Content-Type": "application/json", "Authorization": "Bearer " + operator})
            with browser.open(recipe, timeout=15) as response:
                assert response.status == 201
            assert "Sign in to BrewIoT" in page("/History")
            page("/Workspace/Recipes", expected=404)
            page("/SignIn", {"token": reader}, 400)
            assert "rejected" in login(secrets.token_hex(32))
            home = login(reader)
            history = page("/History")
            assert "Run history" in history and "18888" not in history
            assets = re.findall(r'(?:href|src)="(/[^"]+\.(?:css|js)[^"]*)"', home)
            assert any(asset.startswith("/js/live.") for asset in assets)
            for asset in assets:
                request = urllib.request.Request(web + asset, headers={"Accept-Encoding": "br, gzip"})
                with browser.open(request, timeout=10) as response:
                    assert response.status == 200 and response.read() and response.url == request.full_url
            assert "Test vessel" in home and "Signed in as reader" in home
            assert "Check before start" not in home and "Cancel job" not in home
            assert "Sign in to BrewIoT" in page("/Recipes")
            assert "Sign in to BrewIoT" in page("/Devices")
            assert any(c.name == "__Host-BrewIoT" and c.secure and (c.has_nonstandard_attr("HttpOnly") or c.has_nonstandard_attr("httponly")) for c in jar)
            stream = browser.open(web + "/?handler=Watch&id=" + device, timeout=35)
            assert json.loads(stream.readline().removeprefix(b"data: "))["State"] == "Offline"
            stream.readline()
            assert json.loads(stream.readline().removeprefix(b"data: "))["State"] == "Offline"  # Hub stream, after HTTP snapshot
            stream.readline()
        with stream:
            assert b"Reconnecting" in stream.readline()
            stream.readline()
            with serve("ApiService", api, **config):
                for _ in range(8):
                    data = stream.readline()
                    if data.startswith(b"data: ") and json.loads(data[6:])["State"] == "Offline":
                        break
                else:
                    raise AssertionError("No fresh snapshot after API restart")
                page("/SignIn?handler=Logout", {}, 400)
                page("/SignIn?handler=Logout", {"__RequestVerificationToken": csrf(home)})
                assert "Sign in to BrewIoT" in page("/")
                assert "Signed in as operator" in login(operator)
                assert "Recovery sample" in page("/Recipes")
                assert "https://localhost:18888/" in page("/History")
                recipes()
                dashboard = page("/")
                assert "Check before start" in dashboard and "Cancel job" in dashboard
                batch = re.search(r'id="batch".*?<option value="([^"]+)"', dashboard, re.S)[1]
                fields = dict(device=device, batch=batch, command="check")
                page("/", fields, 400)
                result = page("/", dict(fields, __RequestVerificationToken=csrf(dashboard)))
                assert "Controller offline" in result and "Confirm start" not in result
                devices()
    untrusted = folder / "untrusted.pem"
    badkey = folder / "untrusted.key"
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                    "-subj", "/CN=localhost", "-keyout", str(badkey), "-out", str(untrusted)],
                   check=True, stderr=subprocess.PIPE)
    with serve("Web", web, Operator__Api=api), serve("ApiService", api, **config,
            Kestrel__Certificates__Default__Path=str(untrusted), Kestrel__Certificates__Default__KeyPath=str(badkey)):
        assert "Cannot verify the server certificate" in login(operator)
        assert "Sign in to BrewIoT" in page("/")
    print("TLS, role sessions, anti-forgery, SignalR snapshot, disconnect and recovery passed")
