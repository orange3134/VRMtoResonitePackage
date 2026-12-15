"""Build the Unity package and regenerate Pages from published release assets."""
import argparse
import hashlib
import json
import re
import subprocess
import uuid
from html import escape
from io import BytesIO
from pathlib import Path
from urllib.parse import quote
from zipfile import ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
VPM = ROOT / "vpm"
MANIFEST = json.loads((VPM / "package.json").read_text(encoding="utf-8"))
NAME = MANIFEST["name"]
NUMBER = r"(?:0|[1-9][0-9]*)"
IDENTIFIER = rf"(?:{NUMBER}|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)"
TAG = re.compile(rf"v{NUMBER}\.{NUMBER}\.{NUMBER}(?:-{IDENTIFIER}(?:\.{IDENTIFIER})*)?")
SCRIPTS = ("AvatarExporter", "MaterialExporter", "MeshExporter", "PhysicsExporter", "PrefabConverter")
CONTRACTS = ("AvatarInput", "AvatarMaterial", "AvatarMesh", "AvatarPhysics", "ConversionMessage")


def encode(data):
    return (json.dumps(data, ensure_ascii=False, indent=2) + "\n").encode()


def source_bytes(source):
    # Windows and Linux checkouts must produce byte-identical release assets.
    return source.read_bytes().replace(b"\r\n", b"\n")


def build(tag, output):
    if not TAG.fullmatch(tag):
        raise ValueError(f"Expected vMAJOR.MINOR.PATCH with optional prerelease: {tag}")
    version = tag[1:]
    editor = ROOT / "tools/unity/Editor"
    contracts = ROOT / "src/ResoPon.Contracts"
    files = {
        "package.json": encode(dict(MANIFEST, version=version)),
        "LICENSE.md": source_bytes(ROOT / "LICENSE"),
        "THIRD-PARTY-NOTICES.md": source_bytes(ROOT / "THIRD-PARTY-NOTICES.md"),
        "Editor/ResoPonLogo.png": (editor / "ResoPonLogo.png").read_bytes(),
        "Editor/ResoPon.Editor.asmdef": encode({
            "name": "ResoPon.Editor", "includePlatforms": ["Editor"]
        }),
    }
    for script in SCRIPTS:
        source = editor / f"ResoPon{script}.cs"
        files[f"Editor/{source.name}"] = source_bytes(source)
    for contract in CONTRACTS:
        source = contracts / f"{contract}.cs"
        files[f"Editor/Contracts/{source.name}"] = source_bytes(source)

    # Keep Unity references stable across versions, including directory assets.
    folders = ("Editor", "Editor/Contracts")
    for path in [*files, *folders]:
        guid = uuid.uuid5(uuid.NAMESPACE_URL, f"{NAME}/{path}").hex
        meta = f"fileFormatVersion: 2\nguid: {guid}\n"
        if path in folders:
            meta += "folderAsset: yes\n"
        files[path + ".meta"] = meta.encode()
    output.mkdir(parents=True, exist_ok=True)
    archive = output / f"ResoPon.Unity-{version}.zip"
    with ZipFile(archive, "w") as package:
        for path, data in files.items():
            entry = ZipInfo(path)
            entry.create_system = 3  # Stable ZIP headers on Windows and Linux.
            entry.external_attr = 0o100644 << 16
            package.writestr(entry, data)
    return archive


def gh(*args):
    return subprocess.check_output(["gh", *args])


def assets(release):
    return {asset["name"]: asset for asset in release["assets"]
            if asset["state"] == "uploaded" and asset["size"] > 0}


def publish(tag, archive):
    release = json.loads(gh("api", f"repos/{{owner}}/{{repo}}/releases/tags/{tag}"))
    existing = assets(release)
    if release["draft"] or "ResoPon.exe" not in existing:
        raise ValueError(f"{tag} needs a published ResoPon.exe")
    if release["prerelease"] != ("-" in tag):
        raise ValueError("Prerelease status and tag suffix must match")
    if archive.name not in existing:
        gh("release", "upload", tag, str(archive))


def releases():
    pages = json.loads(gh("api", "--paginate", "--slurp", "repos/{owner}/{repo}/releases?per_page=100"))
    return [item for page in pages for item in page]


def release_order(version):
    core, _, suffix = version.partition("-")
    return not suffix, tuple(map(int, core.split(".")))


def catalog(releases, archive, site, base_url):
    versions = {}
    downloads = {}
    for release in releases:
        tag = release["tag_name"]
        if release["draft"] or not TAG.fullmatch(tag):
            continue
        version = tag[1:]
        available = assets(release)
        asset = available.get(f"ResoPon.Unity-{version}.zip")
        if not asset or "ResoPon.exe" not in available:
            continue
        data = gh("api", "-H", "Accept: application/octet-stream", asset["url"])
        if asset["name"] == archive.name and data != archive.read_bytes():
            raise ValueError(f"Conflicting asset for {tag}")
        with ZipFile(BytesIO(data)) as package:
            manifest = json.loads(package.read("package.json"))
        if manifest["name"] != NAME or manifest["version"] != version:
            raise ValueError(f"Invalid manifest for {tag}")
        versions[version] = dict(manifest, url=asset["browser_download_url"],
                                 zipSHA256=hashlib.sha256(data).hexdigest())
        downloads[version] = available["ResoPon.exe"]["browser_download_url"]
    if archive.stem.removeprefix("ResoPon.Unity-") not in versions:
        raise ValueError("Current release missing from catalog")
    url = base_url.rstrip("/") + "/index.json"
    listing = {"name": "ResoPon", "id": NAME, "author": "orange3134",
               "url": url, "packages": {NAME: {"versions": versions}}}
    site.mkdir(parents=True, exist_ok=True)
    (site / "index.json").write_bytes(encode(listing))
    template = (VPM / "index.html").read_text(encoding="utf-8")
    html = template.replace("@URL@", url).replace("@ENCODED@", quote(url, safe=""))
    # Prefer the newest stable release even when an RC was published later.
    ordered = sorted(downloads, key=release_order, reverse=True)
    html = html.replace("@EXE@", escape(downloads[ordered[0]]))
    links = "".join(f'<option value="{escape(downloads[v])}">{v}</option>' for v in ordered)
    (site / "index.html").write_text(html.replace("@VERSIONS@", links), encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("tag")
    parser.add_argument("--upload", action="store_true")
    parser.add_argument("--pages", metavar="PAGES_URL")
    args = parser.parse_args()
    output = ROOT / ".tmp_verify/vpm"
    archive = build(args.tag, output)
    print(archive)
    if args.upload:
        publish(args.tag, archive)
    if args.pages:
        catalog(releases(), archive, output / "site", args.pages)
