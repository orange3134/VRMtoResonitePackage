#!/usr/bin/env python3
from __future__ import annotations

import argparse
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import sys
import tempfile


@dataclass(frozen=True)
class Role:
    id: str
    aliases: tuple[str, ...]
    description: str
    body: str
    background: bool
    skills: tuple[str, ...]
    signature: str | None
    native_name: str | None = None


@dataclass(frozen=True)
class Destination:
    harness: str
    root: Path

    @property
    def directory(self) -> Path:
        return self.root / {"claude-code": ".claude", "codex": ".codex"}[self.harness] / "agents"


@dataclass(frozen=True)
class NativeFile:
    path: Path
    expected: bytes
    previous: bytes | None
    status: str


def load_roles(skill_directory: Path) -> tuple[Role, ...]:
    payload = json.loads((skill_directory / "references/subagents/roles.json").read_text(encoding="utf-8"))
    if not isinstance(payload, dict) or set(payload) != {"schema_version", "roles"}:
        raise ValueError("invalid role bundle fields")
    if type(payload["schema_version"]) is not int or payload["schema_version"] != 1:
        raise ValueError("unsupported role bundle version")
    if not isinstance(payload["roles"], list) or not payload["roles"]:
        raise ValueError("role bundle must contain roles")
    roles = []
    aliases = set()
    fields = {"id", "aliases", "description", "body", "background", "skills", "signature", "source_sha256"}
    for item in payload["roles"]:
        if not isinstance(item, dict) or set(item) != fields:
            raise ValueError("invalid role fields")
        if not isinstance(item["id"], str) or not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", item["id"]):
            raise ValueError("invalid native persona identifier")
        for key in ("description", "body"):
            if not isinstance(item[key], str) or not item[key].strip():
                raise ValueError(f"{item['id']}: empty or invalid {key}")
        if type(item["background"]) is not bool:
            raise ValueError(f"{item['id']}: background must be boolean")
        if not isinstance(item["source_sha256"], str) or not re.fullmatch(r"[0-9a-f]{64}", item["source_sha256"]):
            raise ValueError(f"{item['id']}: invalid source digest")
        signature = item["signature"]
        if signature is not None and (not isinstance(signature, str) or not signature.strip() or signature.strip() not in (line.strip() for line in item["body"].splitlines())):
            raise ValueError(f"{item['id']}: signature must be null or a line of the persona body")
        for key in ("aliases", "skills"):
            values = item[key]
            if not isinstance(values, list) or not values or any(not isinstance(value, str) or not value.strip() for value in values):
                raise ValueError(f"{item['id']}: invalid {key}")
            if len(set(values)) != len(values):
                raise ValueError(f"{item['id']}: duplicate {key}")
        if item["id"] not in item["aliases"] or aliases.intersection(item["aliases"]):
            raise ValueError("missing canonical alias or duplicate role alias")
        if any(not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", skill) for skill in item["skills"]):
            raise ValueError(f"{item['id']}: invalid sibling skill name")
        aliases.update(item["aliases"])
        roles.append(Role(item["id"], tuple(item["aliases"]), item["description"], item["body"], item["background"], tuple(item["skills"]), signature))
    if not {"poteto-agent", "Comment Sicko", "comment-sicko"}.issubset(aliases):
        raise ValueError("role bundle lacks required pstack aliases")
    return tuple(roles)


ROOT_GUIDANCE = "Resolve other named sibling skills under this installed skills root: "
CODEX_BRIEF = "developer_instructions = "

EFFORT_LEVELS: tuple[str, ...] = ("low", "medium", "high", "xhigh", "max")
EFFORT_AGENT_PREFIX = "pstack-effort-"
EFFORT_DESCRIPTION = (
    "pstack delegate at {level} reasoning effort. Spawn it only when the spawn tool has no "
    "effort parameter and the role's effort resolves to {level} per the pstack-harness skill. "
    "It stands in for general-purpose or a pstack persona, with the persona's briefing at the "
    "top of the prompt and the role's model in the call."
)
DELEGATE_TEMPLATE = Path("references/subagents/effort-delegate.md")
HARNESS_SKILL_READ_RULE = (
    "A cut-off read is no read. A return that is shortened, warns that it was cut, or that you capped with "
    "`head`, `tail`, or a line limit leaves the file or diff unread. Read the missing part before you act."
)
CLAUSES_CLOSING = "Return a thin report: what changed, the evidence for each claim, and what is still open."


def read_rule_preamble(skills_root: Path) -> list[str]:
    plan = shlex.quote(str(skills_root / "pstack-harness/scripts/read-plan.py"))
    return [
        HARNESS_SKILL_READ_RULE,
        "On Codex, a tool call cuts long output from the middle and keeps the start and the end. There, read a file "
        f"with the commands that `python3 {plan} <file> --max-output-tokens <n>` prints, each in its own call and in "
        "order. Set `<n>` to the lowest output cap on those calls, 10000 when you set none. Save a diff or other "
        "long command output to a file outside the repository and read it the same way.",
    ]


def render_brief(role: Role, skills_root: Path) -> str:
    paths = [skills_root / name / "SKILL.md" for name in role.skills]
    for path in paths:
        if not path.is_file():
            raise ValueError(f"{role.id}: missing sibling skill {path}")
    guidance = (
        "Pstack installed skill paths\n\n"
        "Use these local files when the persona below requires a skill read. "
        "Read each required SKILL.md in full; follow its relative references from its directory. "
        + ROOT_GUIDANCE
        + json.dumps(str(skills_root), ensure_ascii=False) + ".\n"
    )
    guidance += "".join(f"- {name}: {json.dumps(str(path), ensure_ascii=False)}\n" for name, path in zip(role.skills, paths))
    guidance += "".join(f"{line}\n" for line in read_rule_preamble(skills_root))
    if role.signature is None and role.native_name is None:
        guidance += f"Put the exact line `persona: {role.id}` on its own line in your first reply.\n"
    return guidance + "\n" + role.body


def render_native(role: Role, destination: Destination, brief: str) -> bytes:
    quote = lambda value: json.dumps(value, ensure_ascii=False)
    if destination.harness == "claude-code":
        content = f"---\nname: {role.id}\ndescription: {quote(role.description)}\n"
        if role.background:
            content += "background: true\n"
        content += "---\n\n" + brief
        marker = "<!-- pstack-generated:v1:{role}:{digest} -->\n"
    else:
        content = f"name = {quote(role.native_name or role.id)}\ndescription = {quote(role.description)}\ndeveloper_instructions = {quote(brief)}\n"
        marker = "# pstack-generated:v1:{role}:{digest}\n"
    encoded = (content + "\n").encode("utf-8")
    return encoded + marker.format(role=role.id, digest=hashlib.sha256(encoded).hexdigest()).encode("ascii")


def managed(content: bytes, role_id: str, harness: str) -> bool:
    prefix, separator, last = content[:-1].rpartition(b"\n")
    if not separator or not content.endswith(b"\n"):
        return False
    if harness == "claude-code":
        pattern = rb"<!-- pstack-generated:v1:" + role_id.encode() + rb":([0-9a-f]{64}) -->"
    else:
        pattern = rb"# pstack-generated:v1:" + role_id.encode() + rb":([0-9a-f]{64})"
    match = re.fullmatch(pattern, last)
    return match is not None and hashlib.sha256(prefix + b"\n").hexdigest().encode() == match[1]


def installed_root(content: bytes, harness: str) -> Path | None:
    try:
        text = content.decode("utf-8")
        if harness != "claude-code":
            brief = json.loads(next(line for line in text.split("\n") if line.startswith(CODEX_BRIEF))[len(CODEX_BRIEF):])
            text = brief if isinstance(brief, str) else ""
        quoted = next(line.partition(ROOT_GUIDANCE)[2] for line in text.split("\n") if ROOT_GUIDANCE in line)
        root, _ = json.JSONDecoder().raw_decode(quoted)
    except (StopIteration, ValueError):
        return None
    return Path(root) if isinstance(root, str) else None


def render_from_installed_root(role: Role, destination: Destination, skills_root: Path, content: bytes) -> bytes | None:
    root = installed_root(content, destination.harness)
    if root is None or root == skills_root:
        return None
    for name in role.skills:
        sibling = root / name / "SKILL.md"
        if not sibling.is_file() or sibling.resolve() != (skills_root / name / "SKILL.md").resolve():
            return None
    return render_native(role, destination, render_brief(role, root))


def validate_destination(destination: Destination) -> None:
    if destination.root.is_symlink() or not destination.root.is_dir():
        raise ValueError(f"destination root must be an existing nonsymlink directory: {destination.root}")
    if destination.harness == "hermes":
        return
    for path in (destination.directory.parent, destination.directory):
        if path.is_symlink() or (path.exists() and not path.is_dir()):
            raise ValueError(f"destination must be a nonsymlink directory: {path}")


def inspect_native(role: Role, destination: Destination, skills_root: Path) -> NativeFile:
    suffix = ".md" if destination.harness == "claude-code" else ".toml"
    path = destination.directory / (role.id + suffix)
    expected = render_native(role, destination, render_brief(role, skills_root))
    if path.is_symlink() or (path.exists() and not path.is_file()):
        return NativeFile(path, expected, None, "conflict")
    if not path.exists():
        return NativeFile(path, expected, None, "missing")
    previous = path.read_bytes()
    if previous == expected or previous == render_from_installed_root(role, destination, skills_root, previous):
        status = "current"
    elif managed(previous, role.id, destination.harness):
        status = "outdated-generated"
    else:
        status = "conflict"
    return NativeFile(path, expected, previous, status)


def load_delegate(skill_directory: Path) -> str:
    path = skill_directory / DELEGATE_TEMPLATE
    if not path.is_file():
        raise ValueError(f"missing effort delegate template: {path}")
    body = path.read_text(encoding="utf-8")
    if not body.strip():
        raise ValueError(f"empty effort delegate template: {path}")
    if body.splitlines()[0].strip() == "---":
        raise ValueError(f"effort delegate template must not have frontmatter: {path}")
    if "{" in body:
        raise ValueError(f"effort delegate template must not be templated: {path}")
    return body


def render_effort(level: str, delegate_body: str) -> bytes:
    quote = lambda value: json.dumps(value, ensure_ascii=False)
    agent_id = EFFORT_AGENT_PREFIX + level
    content = (
        f"---\nname: {agent_id}\ndescription: {quote(EFFORT_DESCRIPTION.format(level=level))}\n"
        f"effort: {level}\n---\n\n" + delegate_body
    )
    encoded = (content + "\n").encode("utf-8")
    marker = f"<!-- pstack-generated:v1:{agent_id}:{{digest}} -->\n"
    return encoded + marker.format(digest=hashlib.sha256(encoded).hexdigest()).encode("ascii")


def inspect_effort(level: str, destination: Destination, delegate_body: str) -> NativeFile:
    agent_id = EFFORT_AGENT_PREFIX + level
    path = destination.directory / (agent_id + ".md")
    expected = render_effort(level, delegate_body)
    if path.is_symlink() or (path.exists() and not path.is_file()):
        return NativeFile(path, expected, None, "conflict")
    if not path.exists():
        return NativeFile(path, expected, None, "missing")
    previous = path.read_bytes()
    if previous == expected:
        status = "current"
    elif managed(previous, agent_id, "claude-code"):
        status = "outdated-generated"
    else:
        status = "conflict"
    return NativeFile(path, expected, previous, status)


def install_files(files: tuple[NativeFile, ...], destination: Destination) -> None:
    validate_destination(destination)
    destination.directory.mkdir(parents=True, exist_ok=True)
    validate_destination(destination)
    for item in files:
        if item.status == "current":
            continue
        temporary = None
        try:
            with tempfile.NamedTemporaryFile(dir=destination.directory, prefix=".pstack-", delete=False) as stream:
                temporary = Path(stream.name)
                stream.write(item.expected)
                stream.flush()
                os.fsync(stream.fileno())
            validate_destination(destination)
            if item.path.is_symlink():
                raise ValueError(f"destination changed during install: {item.path}")
            if item.previous is None:
                os.link(temporary, item.path)
            else:
                if not item.path.is_file() or item.path.read_bytes() != item.previous:
                    raise ValueError(f"destination changed during install: {item.path}")
                os.replace(temporary, item.path)
        finally:
            if temporary is not None:
                temporary.unlink(missing_ok=True)


CLEANUP = {
    "commit": "before every commit or amend",
    "push": "before each push, over every commit not yet pushed",
}


def render_clauses(args: argparse.Namespace, skills_root: Path) -> str:
    """The clauses every delegate brief must carry. The lead adds scope and judgment after them."""
    lines = read_rule_preamble(skills_root)
    preserve = shlex.quote(str(skills_root / "pstack-harness/scripts/preserve.py"))
    lines.append(f"Read `{skills_root / 'poteto-mode/worker.md'}` before anything else. It holds the operator's rules for every started agent.")
    lines += [f"Read the original task in full before any work: {args.source}. It is the source. Notes after it are the lead's reading, each marked quoted, current behavior, or inferred. "
             "Build what you can trace to the source or to the file a mark names. "
             "Report what you cannot trace with the work. Stop without building only when it decides what to build."]
    if args.unattended:
        lines.append("This run is unattended. Do not wait for a human reply. Say so in every brief you write.")
    else:
        lines.append("This run is attended.")
    if args.no_commits:
        lines.append("Do not commit. Return the uncommitted diff so the lead can run the commit checks.")
    else:
        if args.branch:
            lines.append(f"Commit on branch {args.branch}, off trunk, never on trunk itself.")
        else:
            lines.append("The project has no repository trunk yet, so commit on its first branch.")
        lines.append("Never commit credential files such as `.env`, or the user's own notes and data they did not ask to version.")
        lines.append(f"Before every commit, run `python3 {preserve} --since {shlex.quote(args.start_commit)}` and return its last output for each commit. "
                     "Fix each failure in code. Use `--reasons <file>` only where the playbook allows a waiver, and return the file.")
        lines.append(f"Complete deslop's Before each commit check, in `{skills_root / 'deslop/SKILL.md'}`, {CLEANUP[args.cleanup]}, and return one evidence reference for each checked scope.")
        if args.failing_test_first:
            lines.append("Land the failing reproducer in its own commit before the fix, as the playbook orders.")
        else:
            lines.append("Commit the tests with the code that passes them.")
    lines.append("Push a branch or open a PR only when a later line of this brief says to.")
    lines.append("Carry every line above into nested delegates, replacement owners, and fix rounds.")
    lines.append(CLAUSES_CLOSING)
    return "\n".join(f"- {line}" for line in lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description="Check, brief, or register installed pstack personas.")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("brief").add_argument("persona")
    clauses = commands.add_parser("clauses", help="Print the clauses every delegate brief must carry")
    clauses.add_argument("--source", required=True, help="Path to the original task text, spec, or issue")
    clauses.add_argument("--start-commit", default="<start commit>")
    clauses.add_argument("--branch", help="Branch off trunk to commit on. Omit in a project with no repository yet")
    clauses.add_argument("--cleanup", choices=tuple(CLEANUP), default="commit", help="The run's cleanup cadence")
    clauses.add_argument("--unattended", action="store_true")
    clauses.add_argument("--no-commits", action="store_true", help="The lead keeps the commits")
    clauses.add_argument("--failing-test-first", action="store_true",
                         help="Bug fix: the failing reproducer lands in a commit before the fix")
    for command in ("check", "install"):
        subparser = commands.add_parser(command)
        subparser.add_argument("--harness", choices=("claude-code", "codex", "hermes"))
        scope = subparser.add_mutually_exclusive_group()
        scope.add_argument("--project", type=Path)
        scope.add_argument("--user", type=Path)
    args = parser.parse_args()
    skill_directory = Path(os.path.abspath(sys.argv[0])).parent.parent
    skills_root = skill_directory.parent
    if args.command == "clauses":
        sys.stdout.write(render_clauses(args, skills_root))
        return 0
    destination = None
    if args.command != "brief":
        root = args.project or args.user
        if bool(args.harness) != bool(root):
            parser.error("--harness requires exactly one of --project ABS_ROOT or --user ABS_ROOT")
        if args.command == "install" and not root:
            parser.error("install requires --harness and an explicit destination")
        if root and not root.is_absolute():
            parser.error("destination root must be absolute")
        if args.command == "install" and args.harness == "hermes":
            parser.error("Hermes has no supported native agent-file registration; use brief")
        if root:
            destination = Destination(args.harness, root)
    report = {"payload": "invalid", "native_activation": "unverified", "roles": [], "efforts": []}
    try:
        roles = load_roles(skill_directory)
        if args.command == "brief":
            role = next((role for role in roles if args.persona in role.aliases), None)
            if role is None:
                parser.error(f"unknown pstack persona: {args.persona}")
            sys.stdout.write(render_brief(role, skills_root))
            return 0
        if destination and destination.harness == "codex":
            reviewer = skill_directory / "references/subagents/trail-reviewer.md"
            roles += (Role(
                id="trail-reviewer", aliases=(), native_name="trail reviewer",
                description="Independent read-only reviewer for a change or decision trail.",
                body=reviewer.read_text(encoding="utf-8"),
                background=False, skills=("pstack-harness",), signature=None,
            ),)
        for role in roles:
            render_brief(role, skills_root)
        delegate_body = load_delegate(skill_directory)
        report["payload"] = "ready"
        if destination:
            validate_destination(destination)
        if destination and destination.harness != "hermes":
            files = tuple(inspect_native(role, destination, skills_root) for role in roles)
            report["roles"] = [{"id": role.id, "native_file": item.status, "path": str(item.path)} for role, item in zip(roles, files)]
            if destination.harness == "claude-code":
                effort_files = tuple(inspect_effort(level, destination, delegate_body) for level in EFFORT_LEVELS)
                report["efforts"] = [
                    {"id": EFFORT_AGENT_PREFIX + level, "effort": level, "native_file": item.status, "path": str(item.path)}
                    for level, item in zip(EFFORT_LEVELS, effort_files)
                ]
            else:
                effort_files = ()
            if args.command == "install":
                agents_directory_existed = destination.directory.is_dir()
                if not any(item.status == "conflict" for item in files):
                    install_files(files, destination)
                    for row in report["roles"]:
                        row["action"] = "unchanged" if row["native_file"] == "current" else "installed"
                        row["native_file"] = "current"
                if effort_files and not any(item.status == "conflict" for item in effort_files):
                    install_files(effort_files, destination)
                    for row in report["efforts"]:
                        row["action"] = "unchanged" if row["native_file"] == "current" else "installed"
                        row["native_file"] = "current"
                report["agents_directory"] = "existing" if agents_directory_existed else "created"
            success = (
                all(row["native_file"] == "current" for row in report["roles"])
                and all(row["native_file"] == "current" for row in report["efforts"])
            )
        else:
            report["roles"] = [{"id": role.id, "native_file": "unsupported" if destination else "not-requested"} for role in roles]
            success = True
        print(json.dumps(report, indent=2))
        return 0 if success else 1
    except (OSError, ValueError, UnicodeError) as error:
        if args.command == "brief":
            print(f"error: {error}", file=sys.stderr)
        else:
            report["error"] = str(error)
            print(json.dumps(report, indent=2))
        return 1


if __name__ == "__main__":
    sys.exit(main())
