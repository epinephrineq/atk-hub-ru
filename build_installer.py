# -*- coding: utf-8 -*-
"""
Builds a standalone Windows installer (ATK_HUB_RU_Installer.exe)
from the localization files in ./locales/.

Configuration (./locales/meta.json):
  {
    "curAsarVersion": 88,
    "appVersion": 33,
    "modules": ["RU-BDmXvbB1", "RU-D8PRuv0w", "RU-BZm_xdGx"]
  }

Supported inputs in ./locales/:
  - <module>.json (compiled to ESM using ./locales/exports.json)
  - OR prebuilt <module>.js
  - Optional main_patches.json (surgical UTF-8 string replacements for resources/main/app.asar)
  - Optional shell_patches.json (surgical UTF-8 string replacements for resources/app.asar)
"""
import hashlib
import json
import os
import shutil
import subprocess
import zipfile

ROOT = os.path.dirname(os.path.abspath(__file__))
LOCALES_DIR = os.path.join(ROOT, "locales")
SRC_DIR = os.path.join(ROOT, "installer_src")
OUT_EXE = os.path.join(ROOT, "ATK_HUB_RU_Installer.exe")
CSC = r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
FX_DIR = os.path.dirname(CSC)


def load_meta():
    meta_path = os.path.join(LOCALES_DIR, "meta.json")
    if os.path.exists(meta_path):
        with open(meta_path, encoding="utf-8") as f:
            meta = json.load(f)
        return {
            "curAsarVersion": int(meta.get("curAsarVersion", 0)),
            "appVersion": int(meta.get("appVersion", 0)),
            "modules": list(meta["modules"]),
        }
    exports_path = os.path.join(LOCALES_DIR, "exports.json")
    if os.path.exists(exports_path):
        with open(exports_path, encoding="utf-8") as f:
            mods = [k[:-3] if k.endswith(".js") else k for k in json.load(f).keys()]
        return {"curAsarVersion": 0, "appVersion": 0, "modules": mods}
    mods = sorted(
        {
            os.path.splitext(fn)[0]
            for fn in os.listdir(LOCALES_DIR)
            if fn.startswith("RU-") and fn.endswith((".json", ".js"))
        }
    )
    if not mods:
        raise FileNotFoundError(f"No RU-*.json / RU-*.js localization files found in {LOCALES_DIR}")
    return {"curAsarVersion": 0, "appVersion": 0, "modules": mods}


def load_patch_list(filename):
    path = os.path.join(LOCALES_DIR, filename)
    if not os.path.exists(path):
        return []
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    if not isinstance(data, list):
        raise ValueError(f"{filename} must be a JSON array")
    return data


def build_esm_bytes(data_dict, exports_list):
    json_str = json.dumps(data_dict, ensure_ascii=False, separators=(",", ":"))
    parts = [f"var __d={json_str};"]
    export_items = []
    idx = 0
    for exp in exports_list:
        if exp == "default":
            export_items.append("__d as default")
        else:
            if exp not in data_dict:
                raise KeyError(f"Missing top-level key {exp!r} required by exports.json")
            vname = f"_v{idx}"
            idx += 1
            parts.append(f"var {vname}=__d[{json.dumps(exp)}];")
            export_items.append(f"{vname} as {exp}")
    parts.append(f"export{{{','.join(export_items)}}};")
    return "".join(parts).encode("utf-8")


def prepare_js_modules(module_names):
    exports_path = os.path.join(LOCALES_DIR, "exports.json")
    exports_map = {}
    if os.path.exists(exports_path):
        with open(exports_path, encoding="utf-8") as f:
            exports_map = json.load(f)

    built = {}
    for mod in module_names:
        js_name = f"{mod}.js"
        json_name = f"{mod}.json"
        js_path = os.path.join(LOCALES_DIR, js_name)
        json_path = os.path.join(LOCALES_DIR, json_name)

        if os.path.exists(json_path):
            with open(json_path, encoding="utf-8") as f:
                data = json.load(f)
            if js_name not in exports_map:
                raise FileNotFoundError(f"Missing {js_name} entry in {exports_path}")
            built[f"static/{js_name}"] = build_esm_bytes(data, exports_map[js_name])
            print(f"[OK] Compiled {json_name} -> static/{js_name} ({len(built[f'static/{js_name}'])} bytes)")
        elif os.path.exists(js_path):
            with open(js_path, "rb") as f:
                built[f"static/{js_name}"] = f.read()
            print(f"[OK] Using prebuilt {js_name} -> static/{js_name} ({len(built[f'static/{js_name}'])} bytes)")
        else:
            raise FileNotFoundError(f"Neither {json_name} nor {js_name} found in {LOCALES_DIR}")
    return built


def compile_exe(payload_zip, out_exe, include_manifest=True):
    if not os.path.exists(CSC):
        raise FileNotFoundError(f".NET C# compiler not found at {CSC}")

    cmd = [
        CSC,
        "/nologo",
        "/target:winexe",
        "/optimize+",
        "/utf8output",
        f"/out:{out_exe}",
        f"/resource:{payload_zip},payload.zip",
        f"/r:{os.path.join(FX_DIR, 'System.Windows.Forms.dll')}",
        f"/r:{os.path.join(FX_DIR, 'System.Drawing.dll')}",
        f"/r:{os.path.join(FX_DIR, 'System.IO.Compression.dll')}",
        f"/r:{os.path.join(FX_DIR, 'System.Web.Extensions.dll')}",
    ]
    if include_manifest:
        cmd.append(f"/win32manifest:{os.path.join(SRC_DIR, 'app.manifest')}")
    cmd.append(os.path.join(SRC_DIR, "Installer.cs"))

    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        print(res.stdout)
        print(res.stderr)
        raise RuntimeError("csc.exe compilation failed!")


def build_payload_zip(payload_zip):
    meta = load_meta()
    modules = prepare_js_modules(meta["modules"])
    main_patches = load_patch_list("main_patches.json")
    shell_patches = load_patch_list("shell_patches.json")

    node = shutil.which("node")
    if node:
        tmp_js = os.path.join(SRC_DIR, "_check_tmp")
        os.makedirs(tmp_js, exist_ok=True)
        try:
            for rel, blob in modules.items():
                p = os.path.join(tmp_js, os.path.basename(rel))
                with open(p, "wb") as f:
                    f.write(blob)
                r = subprocess.run([node, "--check", p], capture_output=True, text=True)
                if r.returncode != 0:
                    raise SyntaxError(f"Node syntax check failed for {rel}: {r.stderr}")
            print("[OK] Node ESM syntax check passed.")
        finally:
            shutil.rmtree(tmp_js, ignore_errors=True)

    patch_meta = {
        "curAsarVersion": meta["curAsarVersion"],
        "appVersion": meta["appVersion"],
        "modules": list(modules.keys()),
        "patchedHashes": {rel: hashlib.sha256(blob).hexdigest() for rel, blob in modules.items()},
        "hasMainPatches": len(main_patches) > 0,
        "hasShellPatches": len(shell_patches) > 0,
    }

    with zipfile.ZipFile(payload_zip, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        zf.writestr("patch_meta.json", json.dumps(patch_meta, ensure_ascii=False, indent=2).encode("utf-8"))
        if main_patches:
            zf.writestr("main_patches.json", json.dumps(main_patches, ensure_ascii=False, indent=2).encode("utf-8"))
            print(f"[OK] Bundled main_patches.json ({len(main_patches)} files)")
        if shell_patches:
            zf.writestr("shell_patches.json", json.dumps(shell_patches, ensure_ascii=False, indent=2).encode("utf-8"))
            print(f"[OK] Bundled shell_patches.json ({len(shell_patches)} files)")
        for rel, blob in modules.items():
            zf.writestr(rel, blob)
    return meta


def main():
    payload_zip = os.path.join(SRC_DIR, "payload.zip")
    meta = build_payload_zip(payload_zip)
    try:
        compile_exe(payload_zip, OUT_EXE, include_manifest=True)
    finally:
        if os.path.exists(payload_zip):
            os.remove(payload_zip)

    print(
        f"[DONE] Built installer (ASAR v{meta['curAsarVersion']} / App v{meta['appVersion']}): "
        f"{OUT_EXE} ({os.path.getsize(OUT_EXE)} bytes)"
    )


if __name__ == "__main__":
    main()
