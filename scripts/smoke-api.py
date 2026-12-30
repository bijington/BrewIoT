"""Check EF startup and read endpoints on an isolated, empty SQLite database."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import urllib.request

root = Path(__file__).resolve().parents[1]
api = root / "server/BrewIoT.Server.ApiService/bin/Debug/net11.0/BrewIoT.Server.ApiService.dll"
with tempfile.TemporaryDirectory() as directory:
    log = Path(directory) / "api.log"
    env = dict(os.environ, ConnectionStrings__BrewDb=f"Data Source={directory}/smoke.db",
               ASPNETCORE_URLS="http://127.0.0.1:0", DOTNET_ENVIRONMENT="Production")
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
                                             headers={"Content-Type": "application/json"})
                with urllib.request.urlopen(req, timeout=5) as response:
                    return json.load(response)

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

            if not (Path(directory) / "smoke.db").is_file():
                raise RuntimeError("Expected temporary SQLite database")
            print("Fresh SQLite startup and legacy DTO round trips passed")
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
