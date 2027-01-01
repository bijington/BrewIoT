"""Verify the resolved package and project graphs after restore, including transitive references."""
import json
from pathlib import Path
import sys

root = Path(__file__).resolve().parents[1]
checks = {
    "server/BrewIoT.Server.Recipes": set(),
    "client/BrewIoT.Client": {"BrewIoT.Shared.Models"},
    "server/BrewIoT.Server.Web": {"BrewIoT.Shared.Models", "BrewIoT.Server.ServiceDefaults"},
    "shared/BrewIoT.Shared.Models": set(),
    "shared/BrewIoT.Device.Contracts": set(),
    "device/BrewIoT.Device.Core": set(),
    "device/BrewIoT.Device.Runtime": {"BrewIoT.Device.Core", "BrewIoT.Device.Contracts"},
    "device/BrewIoT.Device.Mqtt": {"BrewIoT.Device.Runtime", "BrewIoT.Device.Core", "BrewIoT.Device.Contracts"},
    "device/BrewIoT.Device.Simulator": {"BrewIoT.Device.Runtime", "BrewIoT.Device.Core", "BrewIoT.Device.Contracts"},
}
for project in sys.argv[1:] or checks:
    assets = root / project / "obj/project.assets.json"
    libraries = json.loads(assets.read_text())["libraries"]
    for key, entry in libraries.items():
        name = key.split("/")[0]
        if entry["type"] == "project" and name not in checks[project]:
            raise SystemExit(f"{project} has unexpected project dependency {name}")
        if entry["type"] == "package" and project == "device/BrewIoT.Device.Mqtt":
            if name != "MQTTnet":
                raise SystemExit(f"{project} has unexpected package dependency {name}")
            continue
        if entry["type"] == "package" and (
            project in ("device/BrewIoT.Device.Core", "device/BrewIoT.Device.Runtime", "device/BrewIoT.Device.Simulator")
            or "entityframeworkcore" in name.lower()
            or "mqtt" in name.lower()
            or name.lower().startswith(("npgsql", "microsoft.data.sqlite", "sqlitepclraw"))
        ):
            raise SystemExit(f"{project} has unexpected package dependency {name}")
    print(f"Checked {project}")
