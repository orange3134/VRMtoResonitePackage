"""Compute release choices without changing local or remote Git refs."""
import json
import subprocess

from package import TAG

STAGES = ("alpha", "beta", "rc")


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
    return {"current": current, "stable": stable, "choices": choices, "tags": sorted(tags)}


if __name__ == "__main__":
    print(json.dumps(release_plan(git_tags())))
