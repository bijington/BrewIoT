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
            for route in ("device", "recipe"):
                with urllib.request.urlopen(f"{addresses[0]}/{route}", timeout=5) as response:
                    if response.status != 200 or json.load(response) != []:
                        raise RuntimeError(f"Unexpected /{route} response")
            if not (Path(directory) / "smoke.db").is_file():
                raise RuntimeError("Expected temporary SQLite database")
            print("Fresh SQLite startup and device/recipe reads passed")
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
