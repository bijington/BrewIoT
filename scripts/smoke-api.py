"""Check API startup on temporary SQLite or a dedicated empty Postgres test database."""
import os
from pathlib import Path
import secrets
import sqlite3
import subprocess
import tempfile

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

    subprocess.run(["dotnet", str(api), "--migrate-only"], cwd=directory, env=env,
                   stdout=subprocess.PIPE, check=True, timeout=45)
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
            operator_smoke.verify(addresses[0], env["Authentication__OperatorToken"], env["Authentication__ReaderToken"])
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

    if not postgres:
        with sqlite3.connect(database) as source, sqlite3.connect(Path(directory) / "restored.db") as target:
            source.backup(target)
            if target.execute("PRAGMA integrity_check").fetchall() != [("ok",)] or target.execute("PRAGMA foreign_key_check").fetchall():
                raise RuntimeError("Failed restored database checks")
            if target.execute("SELECT count(*) FROM RecipeVersions").fetchone() != (4,):
                raise RuntimeError("Missing restored recipe versions")
    print("Fresh schema and authenticated v1 API passed")
