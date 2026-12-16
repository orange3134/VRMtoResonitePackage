"""Build the Unity package for the shared pipipigiken listing."""
import argparse
import json
import re
import uuid
from pathlib import Path
from struct import error as StructError
from struct import unpack_from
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


def version_resources(executable):
    pe, = unpack_from("<I", executable, 0x3C)
    if pe < 0x40 or not executable.startswith(b"MZ") or executable[pe:pe + 4] != b"PE\0\0":
        return
    section_count, = unpack_from("<H", executable, pe + 6)
    optional_size, = unpack_from("<H", executable, pe + 20)
    optional = pe + 24
    sections = optional + optional_size
    magic, = unpack_from("<H", executable, optional)
    directories = {0x10B: 96, 0x20B: 112}.get(magic)
    if directories is None or optional_size < directories + 24:
        return
    count, = unpack_from("<I", executable, optional + directories - 4)
    if count < 3:
        return
    rva, size = unpack_from("<II", executable, optional + directories + 16)
    if not rva or not size:
        return

    for section in range(sections, sections + 40 * section_count, 40):
        address, raw_size, raw_offset = unpack_from("<III", executable, section + 12)
        relative = rva - address
        if 0 <= relative <= raw_size - size:
            start = raw_offset + relative
            resources = executable[start:start + size]
            if len(resources) != size:
                raise ValueError("Truncated resource section")
            break
    else:
        return

    def entries(directory):
        named, numbered = unpack_from("<HH", resources, directory + 12)
        for offset in range(directory + 16, directory + 16 + 8 * (named + numbered), 8):
            yield unpack_from("<II", resources, offset)

    directory_flag = 1 << 31
    for kind, names in entries(0):
        if kind != 16 or not names & directory_flag:  # RT_VERSION
            continue
        for _, languages in entries(names ^ directory_flag):
            if not languages & directory_flag:
                raise ValueError("Invalid version resource directory")
            for _, entry in entries(languages ^ directory_flag):
                if entry & directory_flag:
                    raise ValueError("Invalid version resource data entry")
                data_rva, length, _, _ = unpack_from("<IIII", resources, entry)
                offset = data_rva - rva
                if not 0 <= offset < offset + length <= size:
                    raise ValueError("Invalid version resource data")
                yield resources[offset:offset + length]


def version_blocks(data, start, end):
    while start < end:
        size, length, kind = unpack_from("<HHH", data, start)
        stop = start + size
        if not start + 8 <= stop <= end or kind not in (0, 1):
            raise ValueError("Invalid version information block")
        key_start = start + 6
        for key_end in range(key_start, stop - 1, 2):
            if data[key_end:key_end + 2] == b"\0\0":
                break
        else:
            raise ValueError("Unterminated version information key")

        # The UTF-16 key terminator comes before padding to the next DWORD.
        value_start = (key_end + 2 + 3) & ~3
        value_end = value_start + length * (2 if kind == 1 else 1)
        if length and value_end > stop:
            raise ValueError("Truncated version information value")
        key = data[key_start:key_end].decode("utf-16-le")
        children_start = (value_end + 3) & ~3
        yield key, kind, data[value_start:value_end], (children_start, stop)
        start = (stop + 3) & ~3


def product_versions(executable):
    for data in version_resources(executable):
        key, _, _, children = next(version_blocks(data, 0, len(data)))
        if key != "VS_VERSION_INFO":
            raise ValueError("Invalid version information root")
        for key, _, _, tables in version_blocks(data, *children):
            if key != "StringFileInfo":
                continue
            for _, _, _, strings in version_blocks(data, *tables):
                for key, kind, value, _ in version_blocks(data, *strings):
                    if key != "ProductVersion":
                        continue
                    if kind != 1 or len(value) <= 2 or not value.endswith(b"\0\0"):
                        raise ValueError("Invalid ProductVersion string")
                    yield value[:-2].decode("utf-16-le")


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

    # Unity ignores Tools~, so the executable needs no asset metadata.
    executable = output / "ResoPon.exe"
    if not executable.is_file() or not executable.stat().st_size:
        raise ValueError(f"Publish ResoPon.exe {version} to {output} before packaging")
    try:
        executable_bytes = executable.read_bytes()
        versions = sorted(set(product_versions(executable_bytes)))
    except (OSError, ValueError, StructError) as error:
        raise ValueError(f"Cannot read ResoPon.exe ProductVersion in {output}") from error
    if not versions:
        raise ValueError(f"Cannot read ResoPon.exe ProductVersion in {output}")
    if versions != [version]:
        raise ValueError(f"ResoPon.exe ProductVersion is {', '.join(versions)!r}. Expected {version!r}.")
    files["Tools~/ResoPon.exe"] = executable_bytes
    archive = output / f"ResoPon.Unity-{version}.zip"
    with ZipFile(archive, "w") as package:
        for path, data in files.items():
            entry = ZipInfo(path)
            entry.create_system = 3  # Stable ZIP headers on Windows and Linux.
            entry.external_attr = 0o100644 << 16
            package.writestr(entry, data)
    with ZipFile(archive) as package:
        manifest = json.loads(package.read("package.json"))
        if manifest["name"] != NAME or manifest["version"] != version or package.testzip():
            raise ValueError(f"Invalid Unity package for {tag}")
    return archive


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("tag")
    parser.add_argument("--output", type=Path, default=ROOT / ".tmp_verify/vpm")
    args = parser.parse_args()
    try:
        print(build(args.tag, args.output))
    except ValueError as error:
        raise SystemExit(str(error)) from error
