"""Run the production DLL and checks in an isolated headless copy of the game.

No test assembly is installed into the live game. The test bootstrap exits inside
Awake, before loading a player save. Set PARTY_QA_KEEP=1 to retain the test player.
"""
import os
import json
import shutil
import struct
import subprocess
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
PROJECT = Path(__file__).resolve().parents[1]

def write_inspection_model(path):
    points = [(-0.5, -0.5, 0), (0.5, -0.5, 0), (0, 0.5, 0)]
    # Both windings stay visible when the inventory material culls backfaces.
    positions = b"".join(struct.pack("<3f", *p) for p in points + points[::-1])
    scene = {"asset": {"version": "2.0"}, "scene": 0, "scenes": [{"nodes": [0]}],
             "nodes": [{"mesh": 0}], "meshes": [{"primitives": [{"attributes": {"POSITION": 0}, "material": 0}]}],
             "materials": [{"doubleSided": True}], "buffers": [{"byteLength": len(positions)}],
             "bufferViews": [{"buffer": 0, "byteLength": len(positions)}],
             "accessors": [{"bufferView": 0, "componentType": 5126, "count": 6, "type": "VEC3",
                            "min": [-0.5, -0.5, 0], "max": [0.5, 0.5, 0]}]}
    data = json.dumps(scene).encode()
    data += b" " * (-len(data) % 4)
    path.write_bytes(struct.pack("<4sIIII", b"glTF", 2, 28 + len(data) + len(positions), len(data), 0x4e4f534a)
                     + data + struct.pack("<II", len(positions), 0x004e4942) + positions)


def copy_tree(source, destination):
    for entry in source.rglob("*"):
        target = destination / entry.relative_to(source)
        if entry.is_file():
            target.parent.mkdir(parents=True, exist_ok=True)
            try:
                os.link(entry, target)
            except OSError:
                shutil.copy2(entry, target)


def run():
    subprocess.run(["dotnet", "build", str(PROJECT / "Tests" / "Checks.csproj"),
                    "-c", "Release", "--nologo"], check=True)
    parent = ROOT / "artifacts"
    directory = Path(tempfile.mkdtemp(prefix="SilverpinePartyQA-", dir=parent))
    try:
        for name in ("Silverpine.exe", "UnityPlayer.dll", "winhttp.dll", "doorstop_config.ini"):
            shutil.copy2(ROOT / name, directory / name)
        for name in ("MonoBleedingEdge", "BepInEx/core", "Silverpine_Data/Managed",
                     "Silverpine_Data/Plugins", "Silverpine_Data/Resources"):
            copy_tree(ROOT / name, directory / name)
        for path in (ROOT / "Silverpine_Data").iterdir():
            if path.is_file():
                try:
                    os.link(path, directory / "Silverpine_Data" / path.name)
                except OSError:
                    shutil.copy2(path, directory / "Silverpine_Data" / path.name)
        (directory / "party-test-only").touch()
        plugins = directory / "BepInEx/plugins"
        definitions = directory / "BepInEx/config/CustomItemLoader/PartyChecks"
        definitions.mkdir(parents=True)
        coat = {"id": "coat", "name": "Party Check Coat", "clone": "Leather Chest Armor",
                "useCloneVisuals": True, "value": 15, "category": "Clothing",
                "revealing": {"fullyCoversChest": False, "fullyCoversWaist": False,
                              "description": "%NAME% has silver stitching on %HIS% shoulder"},
                "attributeModifiers": {"maxHealth": 12, "fireArmor": 3, "speedBonus": 0.25}}
        cape = dict(coat, id="cape", name="Party Check Cape", equipmentSlot="silverpine.equipslots.back")
        under = dict(coat, id="under", name="Party Check Underlayer", equipmentSlot="silverpine.equipslots.under-top",
                     revealing=dict(coat["revealing"], description="A blue ribbon circles %HIS% sleeve."))
        trousers = dict(coat, id="lining", name="Party Check Lining", equipmentSlot="silverpine.equipslots.under-waist")
        del trousers["revealing"]
        mantle = dict(coat, id="mantle", name="Party Check Mantle", equipmentSlot="silverpine.equipslots.back",
                      revealing={"fullyCoversChest": True, "fullyCoversWaist": True})
        (definitions / "items.json").write_text(json.dumps({"packId": "party.test", "items": [coat, cape, under, trousers, mantle]}))
        copy_tree(ROOT / "BepInEx/plugins/ModdingTools", plugins / "ModdingTools")
        runtime_tools = os.environ.get("PARTY_QA_RUNTIME_TOOLS") or os.environ.get("ModdingToolsDll")
        if runtime_tools:
            target = plugins / "ModdingTools/ModdingTools.dll"
            target.unlink()  # Detach the disposable player's hard link before replacing it.
            shutil.copy2(runtime_tools, target)
        shutil.copy2(PROJECT / "bin/Release/netstandard2.1/CompanionParty.dll", plugins)
        shutil.copy2(PROJECT / "Tests/bin/Release/netstandard2.1/CompanionParty.Checks.dll", plugins)
        optional = ("CustomItemLoader", "AdditionalEquipmentSlots", "AttributeExpansion")
        for label, additions in (("native", ()), ("rendered-native", ()), ("loader", optional[:1]),
                                 ("loader-slots", optional[1:2]), ("all", optional[2:]),
                                 ("loader-expansion", ()), ("native-restore", ()), ("restored", ()),
                                 ("dialogue-compatibility", ()), ("rendered-party", ()), ("appearance", ("Revealing",))):
            if label == "appearance" and not (ROOT / "BepInEx/plugins/Revealing/Revealing.dll").is_file():
                continue
            if label == "dialogue-compatibility":
                # Exercise the installed gold bridge and dialogue parser together
                # with the same assembly preloaders used in the modded game.
                for name in ("SaltExtraDebug.dll", "SaltDialogueImpersonator.dll"):
                    shutil.copy2(ROOT / "BepInEx/plugins" / name, plugins)
                for patcher in (ROOT / "BepInEx/patchers").glob("*.dll"):
                    target = directory / "BepInEx/patchers" / patcher.name
                    target.parent.mkdir(exist_ok=True)
                    shutil.copy2(patcher, target)
            if label == "loader-expansion":
                (plugins / "AdditionalEquipmentSlots").rename(directory / "parked-slots")
            if label == "native-restore":
                for name in ("CustomItemLoader", "AttributeExpansion"):
                    (plugins / name).rename(directory / ("parked-" + name))
            if label == "restored":
                for name in ("CustomItemLoader", "AttributeExpansion"):
                    (directory / ("parked-" + name)).rename(plugins / name)
                (directory / "parked-slots").rename(plugins / "AdditionalEquipmentSlots")
            for name in additions:
                copy_tree(ROOT / "BepInEx/plugins" / name, plugins / name)
            if len(sys.argv) > 1 and label not in sys.argv[1:]:
                continue
            racial_mod = Path(os.environ.get("PARTY_QA_RACIAL_MOD") or
                             ROOT / "BepInEx/plugins/SaltyRacialTraits/SaltyRacialTraits.dll")
            if label == "all" and racial_mod.is_file():
                shutil.copy2(racial_mod, plugins / "SaltyRacialTraits.dll")
            if label == "rendered-party":
                write_inspection_model(definitions / "triangle.glb")
                fixture = {"id": "triangle", "name": "Inspection Triangle", "model": "triangle.glb"}
                (definitions / "items.json").write_text(json.dumps({"packId": "party.test",
                    "items": [coat, cape, under, trousers, mantle, fixture]}))
            report = directory / "party-checks.log"
            report.unlink(missing_ok=True)
            cmd = [str(directory / "Silverpine.exe"), "-batchmode", "-nographics",
                   "-nolog", "-logFile", str(directory / "unity-checks.log")]
            if label in ("rendered-native", "rendered-party"):
                cmd.remove("-nographics")
                cmd.extend(["-party-render-check", "-screen-width", os.getenv("PARTY_WIDTH", "1280"),
                            "-screen-height", os.getenv("PARTY_HEIGHT", "720")])
            print("Starting", label, flush=True)
            with subprocess.Popen(cmd, cwd=directory,
                                  creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)) as game:
                deadline = time.monotonic() + 90
                while not report.exists() and game.poll() is None and time.monotonic() < deadline:
                    time.sleep(0.25)
                if game.poll() is None:
                    game.kill()
                game.wait()
            evidence = report.read_text(encoding="utf-8-sig") if report.exists() else ""
            print(label, evidence, flush=True)
            if not evidence.strip().endswith("PASS"):
                print("Test player:", directory, flush=True)
                for logfile in (directory / "BepInEx/LogOutput.log", directory / "unity-checks.log"):
                    if logfile.exists():
                        print(logfile.read_text(encoding="utf-8-sig", errors="replace")[-9000:])
                raise RuntimeError("Headless party checks failed in " + label)
            if label == "all":
                (plugins / "SaltyRacialTraits.dll").unlink(missing_ok=True)
    except BaseException:
        print("Retained failed test player:", directory, flush=True)
        raise
    else:
        if os.environ.get("PARTY_QA_KEEP") == "1":
            print("Test player:", directory)
        else:
            assert directory.resolve().parent == parent.resolve() and directory.name.startswith("SilverpinePartyQA-")
            shutil.rmtree(directory)


if __name__ == "__main__":
    run()
