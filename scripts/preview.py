"""Start a disposable local recipe workspace. Run with --test for the smoke suite."""
import argparse
from contextlib import ExitStack, contextmanager
from http.cookiejar import CookieJar
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--test", action="store_true")
args = parser.parse_args()


@contextmanager
def serve(project, directory, **settings):
    folder = root / "server" / project
    dll = folder / "bin" / "Debug" / "net11.0" / (project + ".dll")
    log = directory / (project + ".log")
    env = dict(os.environ, ASPNETCORE_URLS="http://127.0.0.1:0", **settings)
    with log.open("w") as output:
        process = subprocess.Popen(["dotnet", str(dll)], cwd=folder, env=env, stdout=output, stderr=subprocess.STDOUT)
        try:
            for _ in range(200):
                try:
                    process.wait(timeout=.2)
                    break
                except subprocess.TimeoutExpired:
                    address = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", log.read_text())
                    if address:
                        yield address[1]
                        return
            raise RuntimeError(f"{project} did not start. Build BrewIoT.Server.slnf first.")
        except Exception:
            print(log.read_text()[-3000:])
            raise
        finally:
            process.terminate()
            try:
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


def seed(api, token):
    def post(path, content):
        request = urllib.request.Request(api + "/api/v1/" + path, json.dumps(content).encode(),
                                         {"Content-Type": "application/json", "Authorization": "Bearer " + token})
        with urllib.request.urlopen(request, timeout=10) as response:
            return json.load(response)

    empty = post("recipes", dict(name="Unscheduled")) if args.test else None
    for name, style, abv, ibu, og, fg, targets, days, published in [
        ("Meadow Wheat", "Belgian witbier", 4.8, 16, 1.047, 1.010, [19, 21, 5], [6, 3, 2], True),
        ("Nightfall Stout", "Oatmeal stout", 6.2, 32, 1.063, 1.016, [18, 20, 4], [9, 5, 2], False),
        ("Sunbeam Lager", "Helles", 4.9, 18, 1.048, 1.011, [11, 16, 2], [12, 4, 7], True),
        ("North Pier IPA", "West Coast IPA", 6.5, 58, 1.062, 1.012, [18, 20, 3], [7, 3, 2], True),
        ("Copper Trail", "American amber ale", 5.4, 34, 1.053, 1.012, [18, 21, 3], [7, 4, 3], False),
    ]:
        stages = [("Primary", "fermentation"), ("Conditioning", "conditioning"), ("Cold crash", "coldCrash")]
        steps = [dict(order=i+1, name=label, phase=phase, targetC=targets[i], durationSeconds=days[i]*86400,
                      controlMode="auto", timingMode="fromTarget", toleranceC=0.5, stabilisationSeconds=60)
                 for i, (label, phase) in enumerate(stages)]
        recipe = post("recipes", dict(name=name, styleName=style, batchVolumeMl=20000, targetAbvPercent=abv,
                                      targetIbu=ibu, targetOriginalGravity=og, targetFinalGravity=fg,
                                      profile=dict(name=name, steps=steps)))
        if published:
            post("versions/" + recipe["id"] + "/publish", {"concurrencyToken": recipe["concurrencyToken"]})


    return empty


def verify(url, empty):
    with urllib.request.urlopen(url + "?id=" + empty["id"], timeout=10) as response:
        html = response.read().decode()
        assert "No stages planned" in html and 'class="chart"' not in html and 'id="edit"' not in html
    browser = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(CookieJar()))

    def load(data=None):
        with browser.open(url, None if data is None else urllib.parse.urlencode(data, doseq=True).encode(),
                          timeout=15) as response:
            return response.read().decode()

    def fields(page):
        return dict(re.findall(r'name="(id|token|__RequestVerificationToken)"[^>]*value="([^"]+)"', page))

    forged_host = urllib.request.Request(url, headers={"Host": "example.invalid"})
    try:
        browser.open(forged_host, timeout=10)
        raise AssertionError("Unexpected Host accepted")
    except urllib.error.HTTPError as error:
        assert error.code == 404
    with browser.open(url + "/Recipes", timeout=10) as response:
        library = response.read().decode()
        assert "Copper Trail" in library and "/Workspace/Recipes?id=" in library
    try:
        browser.open(urllib.request.Request(url + "/Recipes", headers={"Host": "example.invalid"}), timeout=10)
        raise AssertionError("Forged Host reached the editor")
    except urllib.error.HTTPError as error:
        assert error.code == 404
    page = load()
    assert "Copper Trail" in page and "14 d planned" in page
    for asset in ("css/workspace.css", "js/workspace.js"):
        with browser.open(urllib.parse.urljoin(url, "/" + asset), timeout=10) as response:
            assert response.status == 200
    try:
        load({"action": "create", "name": "Forged"})
        raise AssertionError("Missing antiforgery token accepted")
    except urllib.error.HTTPError as error:
        assert error.code == 400
    edit = dict(fields(page), action="save", temperatures=[17.25, 20, 3], seconds=[5400, 30, 11 * 86400 - 5430])
    saved = load(edit)
    assert 'name="seconds" min="1" step="1" value="5400"' in saved and 'value="30"' in saved
    assert "Draft profile saved" in saved and "17.25°C" in saved and "11 d planned" in saved
    assert "Recipe changed" in load(edit)
    published = load(dict(fields(saved), action="publish"))
    assert "Version published" in published
    draft = load(dict(fields(published), action="draft"))
    assert "Version 2" in draft and "17.25°C" in draft
    assert "Test brew" in load(dict(fields(draft), action="create", name="Test brew"))
    print("Workspace assets, antiforgery, edits, conflict, publication and drafts passed")


with tempfile.TemporaryDirectory() as tmp, ExitStack() as stack:
    folder = Path(tmp)
    token = secrets.token_hex(32)
    endpoint = stack.enter_context(serve("BrewIoT.Server.ApiService", folder, DOTNET_ENVIRONMENT="Production", Authentication__AllowLoopbackHttp="true",
                                        Database__Provider="Sqlite", ConnectionStrings__BrewDb=f"Data Source={folder}/preview.db",
                                        Authentication__OperatorToken=token))
    empty = seed(endpoint, token)
    site = stack.enter_context(serve("BrewIoT.Server.Web", folder, DOTNET_ENVIRONMENT="Development",
                                    Preview__Enabled="true", Preview__Token=token, Preview__Api=endpoint))
    location = site + "/Workspace"
    if args.test:
        verify(location, empty)
    else:
        print(f"Disposable preview at {location} — press Ctrl+C to stop", flush=True)
        try:
            while True:
                time.sleep(60)
        except KeyboardInterrupt:
            pass
