"""Collect the MSYS2 UCRT64 x64 native dependency closure, without using runner PATH."""
import collections
import hashlib
import json
import os
from pathlib import Path
import shutil
import sys

import pefile

def main():
    if len(sys.argv) != 3:
        raise SystemExit("usage: bundle_mpv.py <ucrt64/bin> <publish>")
    source = Path(sys.argv[1]).resolve(strict=True)
    publish = Path(sys.argv[2]).resolve(strict=True)
    system = Path(os.environ["SystemRoot"]) / "System32"
    available = {p.name.lower(): p for p in source.iterdir() if p.is_file() and p.suffix.lower() in (".dll", ".exe")}
    system_names = {p.name.lower() for p in system.glob("*.dll")}
    roots = ("libmpv-2.dll", "mpv.exe")
    queue = collections.deque(roots)
    files = {}
    missing = []
    optional = []
    seen = set()
    while queue:
        name = queue.popleft()
        if name in seen:
            continue
        seen.add(name)
        path = available.get(name)
        if path is None:
            missing.append({"file": name, "imported_by": "<root>"})
            continue
        pe = pefile.PE(str(path), fast_load=True)
        try:
            if pe.FILE_HEADER.Machine != 0x8664:
                raise RuntimeError(f"Not an x64 PE: {path.name}")
            pe.parse_data_directories(directories=[
                pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_IMPORT"],
                pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_DELAY_IMPORT"],
            ])
            imports = sorted({entry.dll.decode("ascii").lower()
                for entry in getattr(pe, "DIRECTORY_ENTRY_IMPORT", [])})
            delay = sorted({entry.dll.decode("ascii").lower()
                for entry in getattr(pe, "DIRECTORY_ENTRY_DELAY_IMPORT", [])})
        finally:
            pe.close()
        files[name] = {
            "filename": path.name,
            "bytes": path.stat().st_size,
            "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
            "imports": imports,
            "delay_imports": delay,
        }
        for dep, required in [(x, True) for x in imports] + [(x, False) for x in delay]:
            if dep in available:
                queue.append(dep)
            elif dep.startswith(("api-ms-win-", "ext-ms-win-")) or dep in system_names:
                continue
            else:
                (missing if required else optional).append({"file": dep, "imported_by": name})
    report = {"provider": "MSYS2 UCRT64", "files": files,
              "missing_required": missing, "unresolved_delay_imports": optional}
    (publish / "mpv-runtime-manifest.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"Resolved {len(files)} x64 native files")
    for dep in optional:
        print(f"Optional delay import not bundled: {dep['file']} <- {dep['imported_by']}")
    if missing:
        for dep in missing:
            print(f"MISSING REQUIRED: {dep['file']} <- {dep['imported_by']}", file=sys.stderr)
        raise SystemExit(1)
    engine = publish / "engine"
    external = publish / "mpv"
    engine.mkdir(exist_ok=True)
    external.mkdir(exist_ok=True)
    for name, item in files.items():
        targets = [external] if name.endswith(".exe") else [engine, external]
        for folder in targets:
            target = folder / item["filename"]
            if target.exists() and hashlib.sha256(target.read_bytes()).hexdigest() != item["sha256"]:
                raise RuntimeError(f"Refusing to overwrite a different runtime file: {target.name}")
            shutil.copy2(available[name], target)
            if hashlib.sha256(target.read_bytes()).hexdigest() != item["sha256"]:
                raise RuntimeError(f"Copy verification failed: {target.name}")
    prefix = source.parent
    for folder in (engine, external):
        fonts = prefix / "etc" / "fonts"
        if fonts.is_dir():
            shutil.copytree(fonts, folder / "etc" / "fonts", dirs_exist_ok=True)
    licenses = prefix / "share" / "licenses"
    if licenses.is_dir():
        shutil.copytree(licenses, publish / "third-party-licenses", dirs_exist_ok=True)
    (publish / "THIRD-PARTY.txt").write_text(
        "Native runtime: MSYS2 UCRT64 mpv and dependencies\n"
        "Package versions: mpv-packages.txt\n"
        "Binary hashes/imports: mpv-runtime-manifest.json\n"
        "Package recipes and source references: https://github.com/msys2/MINGW-packages\n"
        "Package archive/source index: https://repo.msys2.org/mingw/\n"
        "mpv upstream: https://github.com/mpv-player/mpv\n"
        "Public distribution requires review of corresponding-source and license obligations.\n",
        encoding="utf-8")
    print("Native file closure copied and SHA256 verified")

if __name__ == "__main__":
    main()
