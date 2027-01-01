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
import urllib.error
import urllib.parse
import urllib.request

root = Path(__file__).resolve().parents[1]


def origin():
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        return "https://localhost:" + str(listener.getsockname()[1])


@contextmanager
def serve(name, url, **settings):
    project = root / "server" / ("BrewIoT.Server." + name)
    dll = project / "bin/Debug/net11.0" / (project.name + ".dll")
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


def shared_test(test):
    child = dict(environment, BREWIOT_EDITOR_API=api, BREWIOT_EDITOR_TOKEN=operator)
    subprocess.run(["dotnet", "test", str(root / "tests/BrewIoT.Contracts.Tests"), "--no-build",
                    "--filter", "FullyQualifiedName~" + test], env=child, check=True, timeout=60)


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
    config = dict(Authentication__OperatorToken=operator, Authentication__ReaderToken=reader,
                  ConnectionStrings__BrewDb="Data Source=" + str(folder / "data.db"))
    with serve("Web", web, Operator__Api=api):
        with serve("ApiService", api, **config):
            req = urllib.request.Request(api + "/api/v1/devices",
                json.dumps(dict(name="Test vessel", platform="Sim", firmwareVersion="1", protocolVersion=1)).encode(),
                {"Content-Type": "application/json", "Authorization": "Bearer " + operator})
            with browser.open(req, timeout=15) as response:
                device = json.load(response)["id"]
            assert "Sign in to BrewIoT" in page("/")
            page("/Workspace/Recipes", expected=404)
            page("/SignIn", {"token": reader}, 400)
            assert "rejected" in login(secrets.token_hex(32))
            home = login(reader)
            assert "Test vessel" in home and "Signed in as reader" in home
            assert "Sign in to BrewIoT" in page("/Recipes")
            assert "Sign in to BrewIoT" in page("/Devices")
            assert any(c.name == "__Host-BrewIoT" and c.secure and (c.has_nonstandard_attr("HttpOnly") or c.has_nonstandard_attr("httponly")) for c in jar)
            stream = browser.open(web + "/?handler=Watch&id=" + device, timeout=35)
            assert stream.readline().strip() == b"data: Offline"
            stream.readline()
            assert stream.readline().strip() == b"data: Offline"  # Hub stream, after HTTP snapshot
            stream.readline()
        with stream:
            assert b"Reconnecting" in stream.readline()
            stream.readline()
            with serve("ApiService", api, **config):
                for _ in range(8):
                    data = stream.readline()
                    if data.strip() == b"data: Offline":
                        break
                else:
                    raise AssertionError("No fresh snapshot after API restart")
                page("/SignIn?handler=Logout", {}, 400)
                page("/SignIn?handler=Logout", {"__RequestVerificationToken": csrf(home)})
                assert "Sign in to BrewIoT" in page("/")
                assert "Signed in as operator" in login(operator)
                recipes()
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
