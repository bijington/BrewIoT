"""Exercise the protected web session and shared HTTP/SignalR client over local TLS."""
from contextlib import contextmanager
from http.cookiejar import CookieJar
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
            page("/SignIn", {"token": reader}, 400)
            assert "rejected" in login(secrets.token_hex(32))
            home = login(reader)
            assert "Test vessel" in home and "Signed in as reader" in home
            assert "Sign in to BrewIoT" in page("/Recipes")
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
                page("/Recipes")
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
