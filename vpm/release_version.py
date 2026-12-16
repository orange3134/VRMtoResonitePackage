"""Plan and check releases without changing local or remote Git refs."""
import argparse
import json
import subprocess

from package import TAG

STAGES = ("alpha", "beta", "rc")


def release_commit(tag, create):
    if not TAG.fullmatch(tag):
        raise SystemExit("Expected vMAJOR.MINOR.PATCH with an optional prerelease suffix.")
    if subprocess.check_output(["git", "status", "--porcelain", "--untracked-files=normal"]):
        raise SystemExit("Commit or remove pending changes before releasing.")

    head = subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip()
    ref = f"refs/tags/{tag}"
    if subprocess.check_output(["git", "tag", "--list", tag]):
        local = subprocess.check_output(["git", "rev-parse", ref + "^{commit}"], text=True).strip()
        if create or local != head:
            raise SystemExit(f"Tag {tag} already exists locally at {local}.")

    peeled = ref + "^{}"
    lines = subprocess.check_output(["git", "ls-remote", "--tags", "origin", ref, peeled], text=True)
    refs = {name: sha for sha, name in (line.split("\t") for line in lines.splitlines())}
    remote = refs.get(peeled, refs.get(ref))
    if remote and (create or remote != head):
        raise SystemExit(f"Tag {tag} already exists on origin at {remote}.")
    return head


def git_tags():
    local = subprocess.check_output(["git", "tag", "--list", "v*"])
    remote = subprocess.check_output(["git", "ls-remote", "--tags", "--refs", "origin", "refs/tags/v*"])
    names = set(local.decode(errors="replace").splitlines())
    for line in remote.decode(errors="replace").splitlines():
        names.add(line.split("refs/tags/", 1)[1])
    return {tag for tag in names if TAG.fullmatch(tag)}


def version_key(tag):
    core, _, suffix = tag[1:].partition("-")
    numbers = tuple(map(int, core.split(".")))
    parts = tuple((0, int(item)) if item.isdigit() else (1, item) for item in suffix.split("."))
    return numbers, not suffix, parts


def release_plan(tags):
    current = max(tags, key=version_key, default=None)
    stable = max((tag for tag in tags if "-" not in tag), key=version_key, default=None)
    active = current != stable
    choices = {}
    if stable:
        (major, minor, patch), _, _ = version_key(stable)
        next_minor = f"v{major}.{minor + 1}.0"
        patch_tag = f"v{major}.{minor}.{patch + 1}"
        if not active:
            choices.update(Patch=patch_tag, Minor=next_minor, Major=f"v{major + 1}.0.0")
    else:
        next_minor = "v1.0.0"
        if not active:
            choices["Stable"] = next_minor

    target = current.partition("-")[0] if active else next_minor
    stage = current.split("-", 1)[1].split(".")[0] if active else None
    stages = STAGES[STAGES.index(stage):] if stage in STAGES else STAGES
    for name in stages:
        prefix = f"{target}-{name}."
        serials = [int(tag[len(prefix):]) for tag in tags
                   if tag.startswith(prefix) and tag[len(prefix):].isdigit()]
        candidate = prefix + str(max(serials, default=0) + 1)
        if not active or version_key(candidate) > version_key(current):
            label = "RC" if name == "rc" else name.capitalize()
            choices[label] = candidate

    if active:
        choices["Stable"] = target
        if stable and patch_tag != target:
            choices["Patch"] = patch_tag
    return {"current": current, "stable": stable, "choices": choices}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--check-tag")
    parser.add_argument("--create", action="store_true")
    args = parser.parse_args()
    if args.check_tag is not None:
        print(release_commit(args.check_tag, args.create))
    else:
        print(json.dumps(release_plan(git_tags())))
