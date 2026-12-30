#!/usr/bin/env python3
"""Packages apworld/bingopelago into dist/bingopelago.apworld. Needs only the Python standard library.

Usage: python apworld/build_apworld.py [output folder] [version]
Without a version it uses the one in archipelago.json.
"""
import json
import sys
import zipfile
from pathlib import Path

WORLD = Path(__file__).resolve().parent / "bingopelago"
CONTAINER_VERSION = 7  # APWorld container format, see worlds/Files.py in Archipelago
SKIPPED = {"test", "__pycache__", ".apignore", "archipelago.json"}


def main() -> None:
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else WORLD.parent.parent / "dist"
    output.mkdir(parents=True, exist_ok=True)
    target = output / f"{WORLD.name}.apworld"

    manifest = json.loads((WORLD / "archipelago.json").read_text(encoding="utf-8"))
    manifest.update(version=CONTAINER_VERSION, compatible_version=CONTAINER_VERSION)
    if len(sys.argv) > 2:
        manifest["world_version"] = sys.argv[2]

    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for path in sorted(WORLD.rglob("*")):
            relative = path.relative_to(WORLD)
            if path.is_file() and not SKIPPED.intersection(relative.parts):
                archive.write(path, f"{WORLD.name}/{relative.as_posix()}")
        archive.writestr(f"{WORLD.name}/archipelago.json", json.dumps(manifest, indent=2))
    print(f"Created {target}")


if __name__ == "__main__":
    main()
