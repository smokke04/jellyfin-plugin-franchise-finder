#!/usr/bin/env python3
"""Build the plugin and serve a private plugin catalogue to jellyfin-test.

  package [BASE_URL] [--version V] [--merge MANIFEST]
                      - dotnet publish, zip the dll + meta.json into dist/, write dist/manifest.json
                        (default BASE_URL http://t3code:8765, the T3 container on t3code_default).
                        --version: exact version (releases); --merge: add to an existing manifest
                        (keeps older versions installable) and write the result there
  serve [PORT]        - serve dist/ over HTTP (default 8765); run it in the background
  install             - add the dev catalogue to jellyfin-test, install the newest build, restart.
                        Test server only: refuses any other URL.

Every package gets version major.minor.<days since 2026-01-01>.<minute of day> (UTC) so
Jellyfin sees each dev build as an update. Env for install: JELLYFIN_TEST_API_KEY.
"""
import datetime, hashlib, http.server, json, os, re, subprocess, sys, urllib.parse, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / "dist"
PROJ = ROOT / "Jellyfin.Plugin.Recommender"
TEST = "http://jellyfin-test:8096"
REPO_NAME = "Franchise Finder (dev)"


def meta():
    """Tiny parser for our flat build.yaml (scalars, '>' folded blocks, one list)."""
    out, key, lines = {}, None, (ROOT / "build.yaml").read_text().splitlines()
    for ln in lines:
        if ln.startswith("---") or not ln.strip():
            continue
        m = re.match(r"^(\w+):\s*(.*)$", ln)
        if m:
            key, val = m.group(1), m.group(2).strip()
            out[key] = [] if val == "" else ("" if val == ">" else val.strip('"'))
        elif ln.startswith("- "):
            out[key].append(ln[2:].strip('"'))
        else:
            out[key] = (out[key] + " " + ln.strip()).strip()
    return out


def package(base_url, version=None, merge=None):
    m = meta()
    d = datetime.datetime.now(datetime.UTC) - datetime.datetime(2026, 1, 1, tzinfo=datetime.UTC)
    # Assembly version parts must stay <= 65535: major.minor.<days since 2026-01-01>.<minute of day>
    version = version or ".".join(m["version"].split(".")[:2] + [str(d.days), str(d.seconds // 60)])
    version = ".".join((version.lstrip("v").split(".") + ["0"] * 4)[:4])
    pub = DIST / "publish"
    env = dict(os.environ, DOTNET_SYSTEM_GLOBALIZATION_INVARIANT="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
               PATH=f"{Path.home()}/.dotnet:{os.environ['PATH']}")
    subprocess.run(["dotnet", "publish", str(PROJ), "-c", "Release", "-o", str(pub),
                    f"-p:Version={version}", f"-p:AssemblyVersion={version}", f"-p:FileVersion={version}"],
                   check=True, env=env)
    ts = datetime.datetime.now(datetime.UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
    info = {"guid": m["guid"], "name": m["name"], "description": m["description"], "overview": m["overview"],
            "owner": m["owner"], "category": m["category"]}
    zname = f"recommender_{version}.zip"
    with zipfile.ZipFile(DIST / zname, "w", zipfile.ZIP_DEFLATED) as z:
        for a in m["artifacts"]:
            z.write(pub / a, a)
        z.writestr("meta.json", json.dumps(dict(info, version=version, targetAbi=m["targetAbi"], timestamp=ts,
                                                changelog=m["changelog"], status="Active", autoUpdate=True,
                                                imagePath="", assemblies=[]), indent=2))
    md5 = hashlib.md5((DIST / zname).read_bytes()).hexdigest()
    entry = {"version": version, "changelog": m["changelog"], "targetAbi": m["targetAbi"],
             "sourceUrl": f"{base_url.rstrip('/')}/{zname}", "checksum": md5, "timestamp": ts}
    versions = [entry]
    if merge and Path(merge).exists():
        old = json.loads(Path(merge).read_text())
        versions += [v for p in old if p["guid"] == info["guid"] for v in p["versions"] if v["version"] != version]
    manifest = json.dumps([dict(info, imageUrl=m.get("imageUrl", ""), versions=versions)], indent=2) + "\n"
    (DIST / "manifest.json").write_text(manifest)
    if merge:
        Path(merge).write_text(manifest)
    for old in DIST.glob("recommender_*.zip"):  # keep only the newest few builds
        if old.name != zname and old.stat().st_mtime < (DIST / zname).stat().st_mtime - 7 * 86400:
            old.unlink()
    print("packaged", version, "->", DIST / zname)


def serve(port):
    os.chdir(DIST)
    http.server.ThreadingHTTPServer(("0.0.0.0", port), http.server.SimpleHTTPRequestHandler).serve_forever()


def install(base_url):
    sys.path.insert(0, str(ROOT / "scripts"))
    from test_server import call  # same auth header handling; test_server.call refuses prod writes
    tok = os.environ["JELLYFIN_TEST_API_KEY"]
    entry = json.loads((DIST / "manifest.json").read_text())[0]
    manifest_url = base_url.rstrip("/") + "/manifest.json"
    repos = call(TEST, "/Repositories", tok)
    if manifest_url not in {r["Url"] for r in repos}:
        repos.append({"Name": REPO_NAME, "Url": manifest_url, "Enabled": True})
        call(TEST, "/Repositories", tok, "POST", repos)
    v = entry["versions"][0]["version"]
    q = urllib.parse.urlencode({"assemblyGuid": entry["guid"], "version": v, "repositoryUrl": manifest_url})
    call(TEST, f"/Packages/Installed/{urllib.parse.quote(entry['name'])}?{q}", tok, "POST")
    print("install queued:", entry["name"], v, "- restarting jellyfin-test")
    call(TEST, "/System/Restart", tok, "POST")


if __name__ == "__main__":
    cmd, args = (sys.argv[1] if len(sys.argv) > 1 else ""), sys.argv[2:]
    DIST.mkdir(exist_ok=True)
    if cmd == "package":
        opts = {a: args[i + 1] for i, a in enumerate(args) if a in ("--version", "--merge")}
        pos = [a for i, a in enumerate(args) if not a.startswith("--") and (i == 0 or args[i - 1] not in opts)]
        package(pos[0] if pos else "http://t3code:8765", opts.get("--version"), opts.get("--merge"))
    elif cmd == "serve": serve(int(args[0]) if args else 8765)
    elif cmd == "install": install(args[0] if args else "http://t3code:8765")
    else: raise SystemExit(__doc__)
