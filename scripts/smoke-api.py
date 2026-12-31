"""Check API startup and import on temporary SQLite or a dedicated empty Postgres test database."""
import json
import os
from pathlib import Path
import secrets
import sqlite3
import subprocess
import tempfile
import urllib.request

import operator_smoke

root = Path(__file__).resolve().parents[1]
api = root / "server/BrewIoT.Server.ApiService/bin/Debug/net11.0/BrewIoT.Server.ApiService.dll"
with tempfile.TemporaryDirectory() as directory:
    log = Path(directory) / "api.log"
    postgres = os.getenv("BREWIOT_SMOKE_POSTGRES")
    database = Path(directory) / "smoke.db"
    env = dict(os.environ, ConnectionStrings__BrewDb=postgres or f"Data Source={database}",
               ASPNETCORE_URLS="http://127.0.0.1:0", DOTNET_ENVIRONMENT="Production", Authentication__AllowLoopbackHttp="true")
    env["Authentication__OperatorToken"] = secrets.token_hex(32)
    env["Authentication__ReaderToken"] = secrets.token_hex(32)
    if postgres:
        env["Database__Provider"] = "Postgres"
    else:
        env.pop("Database__Provider", None)

    def maintenance(flag):
        return subprocess.run(["dotnet", str(api), flag], cwd=directory, env=env, text=True,
                              stdout=subprocess.PIPE, check=True, timeout=45).stdout

    maintenance("--migrate-only")
    with log.open("w") as output:
        process = subprocess.Popen(["dotnet", str(api)], cwd=directory, env=env,
                                   stdout=output, stderr=subprocess.STDOUT)
        try:
            for _ in range(150):
                try:
                    process.wait(timeout=0.2)
                    raise RuntimeError("API exited during startup")
                except subprocess.TimeoutExpired:
                    addresses = [line.split("Now listening on: ")[1].strip()
                                 for line in log.read_text().splitlines()
                                 if "Now listening on: http://127.0.0.1:" in line]
                    if addresses:
                        break
            else:
                raise TimeoutError("API did not start")
            def request(route, payload=None):
                data = None if payload is None else json.dumps(payload).encode()
                req = urllib.request.Request(f"{addresses[0]}/{route}", data=data,
                                             headers={"Content-Type": "application/json",
                                                      "Authorization": "Bearer " + env["Authentication__OperatorToken"]})
                with urllib.request.urlopen(req, timeout=5) as response:
                    return json.load(response)

            operator_smoke.verify(addresses[0], env["Authentication__OperatorToken"], env["Authentication__ReaderToken"])
            for route in ("device", "recipe", "job"):
                if request(route) != []:
                    raise RuntimeError(f"Unexpected /{route} response")

            device = request("device", {"name": "Test", "deviceType": 1})
            recipe = request("recipe", {"name": "Example", "version": 1})
            if request("device") != [device] or request("recipe") != [recipe]:
                raise RuntimeError("Legacy create and read DTOs differ")

            device_id = device["id"]
            reading = request(f"device/reading/{device_id}", {
                "timestamp": "2026-12-30T12:00:00Z", "liquidTemperature": 18.5,
                "ambientTemperature": 19, "targetTemperature": 18})
            latest = request(f"device/latest-reading/{device_id}")
            if ("device" in latest or latest["deviceId"] != device_id or latest["id"] != reading["id"]
                    or latest["liquidTemperature"] != 18.5 or request(f"device/readings/{device_id}") != [latest]):
                raise RuntimeError("Unexpected reading projection")

            job = request("job", {"device": device, "recipe": recipe})
            if (job["deviceId"] != device_id or job["recipeId"] != recipe["id"]
                    or job.get("device") or job.get("recipe") or request("job") != [job]):
                raise RuntimeError("Unexpected job projection")

            if not postgres and not database.is_file():
                raise RuntimeError("Expected temporary SQLite database")
            if postgres and database.exists():
                raise RuntimeError("Unexpected local fallback database")
        except Exception:
            print(log.read_text())
            raise
        finally:
            process.terminate()
            try:
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()

    def check_import(expected):
        report = next(json.loads(line) for line in maintenance("--import-legacy").splitlines()
                      if line.startswith('{"Imported":'))
        if (report["Imported"], report["Unchanged"]) != expected or report["Review"] or (
                report["PreservedJobs"], report["PreservedReadings"]) != (1, 1):
            raise RuntimeError("Unexpected import report")

    check_import((2, 0))
    if not postgres:
        restored = Path(directory) / "restored.db"
        with sqlite3.connect(database) as source, sqlite3.connect(restored) as target:
            source.backup(target)
            if target.execute("PRAGMA integrity_check").fetchall() != [("ok",)] or target.execute("PRAGMA foreign_key_check").fetchall():
                raise RuntimeError("Failed restored database checks")
        env["ConnectionStrings__BrewDb"] = f"Data Source={restored}"
    check_import((0, 2))
    print(f"{'Postgres' if postgres else 'SQLite'} startup, DTOs and repeatable import passed")
