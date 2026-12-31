"""Exercise the Razor consumers of the authenticated v1 API over local TLS."""
from contextlib import contextmanager
from http.cookiejar import CookieJar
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
    with serve("ApiService", api, **config), serve("Web", web, services__apiservice__https__0=api):
        def post(path, action, **fields):
            fields["__RequestVerificationToken"] = csrf(page(path))
            return page(path + "?handler=" + action, fields)

        page("/Recipes?handler=Connect", {"token": operator}, 400)
        assert "Create draft" in post("/Recipes", "Connect", token=operator)
        assert "Amber" in post("/Recipes", "Create", name="Amber")
        listing = post("/Devices", "Register", Name="Vessel", Platform="Pi", FirmwareVersion="1", ProtocolVersion=1)
        assert "Vessel" in listing
        device = re.search(r'name="id" value="([^"]+)"', listing)[1]
        version = re.search(r'name="Version" value="(\d+)"', listing)[1]
        listing = post("/Devices", "Rename", id=device, Version=version, Name="Tank")
        assert "Tank" in listing
        assert "Conflict" in post("/Devices", "Archive", id=device, Version=version)
        assert "API token" in post("/Devices", "Connect")
        assert "Amber" in post("/Recipes", "Connect", token=reader)
        assert "Forbidden" in post("/Recipes", "Create", name="Denied")
        print("Authenticated Razor recipes, devices, concurrency and authorisation passed")
