#!/usr/bin/env python3
"""Print the route, worklist, skill loads, and gates for one poteto-mode playbook.

Only routed playbooks accept risk facts. With no facts or override, their route
is pending and the script exits 3. The pending text plan asks for the five risk
facts in its opening item. With all five facts, the script applies the routing
policy in references/routes.md. The same facts give the same route on every harness.
The script treats low evidence as unknown if it says a check was skipped or
never performed, has fewer than two whitespace-separated words, is shorter
than eight characters, or contains fewer than two words other than filler and counts.
Steps and their outcome sentences come from the playbook file, which owns them. Gates, panels,
the flags of code-changing playbooks, and the step that holds a playbook's independent scrutiny
come from routes.json beside the mode entry. Only a code-changing playbook lists its step loads
before the first edit. Any other playbook prints each load under its step.

A plan inspects the current directory for its default endpoint. Pass --project DIR
to inspect another directory. DIR must exist and need not be in a Git repository.
Each Git lookup has five seconds. If the first lookup times out, the plan treats
Git as unavailable. A timeout checking for a repository gives "no Git repository".
A timeout listing remotes gives "no remote". SSH alias lookups across all remotes
share five seconds. The plan uses each unresolved alias as written.

Use --step N to print the step's full text and the route's gates without inspecting
a repository. For a routed playbook, include --route with the route the plan
printed. For other playbooks, --route is optional with --step.
A full plan rejects --route. A step rejects risk facts,
--user-route, --raise-to, --reason, and --json.

On the lightweight route, the step lists the skills it keeps and labels conditional
loads separately. For a code-changing playbook, a step that runs Opening a PR
includes the reminder to commit even when the push or PR is skipped.

Use --reason only with --raise-to. On a routed playbook, --raise-to requires
a nonblank reason.
Supply each risk fact, --user-route, --raise-to, --reason, --step, --route,
--harness, and --project at most once. Arguments must be valid UTF-8.
Without --harness, text output shows loads as file reads. The script writes a
one-line notice to stderr only after rendering a text plan or step. A pending
text plan includes the notice and exits with status 3.
The opening item in a text plan asks whether the run is attended or unattended.
For work that commits, the item also says where to start and when to check
whether the repository is gated.
On a usage error, the script writes one line to stderr and exits with status 2.
"""
import argparse
import contextlib
import hashlib
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import time
from pathlib import Path
from urllib.parse import urlsplit

MODE = Path(__file__).resolve().parents[1]
ROUTES = ("lightweight", "standard", "intensive")
LEVELS = ("low", "material", "unknown")
STEP = re.compile(r"^(\d+)\. (.*)$")
BOLD = re.compile(r"\*\*(.+?)\*\*")
LOAD = re.compile(r"call the Skill tool with `([a-z0-9-]+)`", re.I)
NAMED = re.compile(r"(?:`([a-z0-9-]+)`|\*\*([a-z0-9-]+)\*\*) skill")
SENTENCE_END = re.compile(r"(?<=[.!?])\s")
FULL_READ = "Read this playbook in full."
REPLY = "**Reply:**"
OPENS_WITH_CONDITION = re.compile(r"^\W*(If|When|Where|For|In|On the|Once|Unless|Otherwise|Only)\b")
WORD = re.compile(r"\bn/a\b|[^\W_]\w*(?:'\w+)?")
NO_CHECK = re.compile(r"\b(?:not|never|\w+n't)\s+(?:yet\s+|been\s+|really\s+)?(?:check|look|verif(?:y|ied)|test|inspect|review)(?:ed|s)?\b"
                      r"|\bskipped\s+(?:the\s+)?(?:check|look|verification|test|inspection|review)s?\b")
THIN_WORDS = frozenset("""ok okay fine none n/a na unknown low tbd yes no same trivial nothing not did didn't never check checked
unchecked verified unverified evidence applicable trust me to it is and file files line lines loc change changes changed insertion
insertions deletion deletions touched one two three four five six seven eight nine ten""".split())
PENDING_EXIT = 3
RECEIPTS = "PSTACK_PLAN_RECEIPTS"
DELEGATE_REVIEW = ("delegate review of the diff to a subagent through the `trail reviewer` role. Call the Skill tool with "
                   "`pstack-harness`, then follow its **Spawn a role** section: run its resolver for `trail reviewer` with "
                   "`--work-model` set to your own model and effort (on Codex, omit it), and spawn with what it prints. "
                   "Wait for the subagent's result before {wait}.")
SCRUTINY_REMOTE = ("Credit an existing independent review of the current revision. Or name human PR review as the scrutiny, "
                   "record the revision it must cover, and report delivery as pending review. Otherwise " + DELEGATE_REVIEW)
SCRUTINY_LOCAL = ("No pull request opens by default, so no PR review exists to credit. " + DELEGATE_REVIEW[0].upper()
                  + DELEGATE_REVIEW[1:] + " If the user asks for a PR, name human PR review as the scrutiny instead, and "
                  "report delivery as pending review.")
SCP_REMOTE = re.compile(r"^(?:[^/:]+@)?([^@/:]+):")
RUN_PR = re.compile(r"\bRun \*\*Opening a PR\*\*")
KEEP_COMMITS = "   still commit when the push or PR is skipped"
SURROGATE = re.compile("[\udc80-\udcff]")
WHEN_HOLDS = "   load only when the step's own condition holds: "
ONLY_WHEN = "   only when its condition holds: "
IN_ITEM_SCRUTINY = "   independent scrutiny: "
NO_CHANGE_ENDPOINT = ("what this playbook's Reply line names", "this playbook does not produce a code change")
LOOKUP_SECONDS = 5
NO_HARNESS = ("plan.py: no --harness given, so each load prints as a file read. On a CLI with a Skill tool, such as "
              "Claude Code, pass --harness.")
RUN_STATE = ("   run state: attended or unattended, per references/unattended.md. New work that commits starts in a git "
             "worktree off trunk, and a playbook that names a branch keeps it. If `git worktree add` fails and the checkout "
             "holds no unrelated changes, branch off trunk there. Before the first commit, record whether the "
             "repository is gated: your brief says so, `NO_MISTAKES_GATE` is set, it commits `.no-mistakes.yaml`, or "
             "`git remote get-url no-mistakes` succeeds. In a gated repository, read references/gated-publish.md in full first.")


class PlanParser(argparse.ArgumentParser):
    def error(self, message):
        message = " ".join(message.splitlines()).rstrip(".")
        self.exit(2, f"{self.prog}: error: {message}. Run {self.prog} --help for the flags.\n")


class Once(argparse.Action):
    """Refuse a repeated flag, so a later value cannot silently replace an earlier one."""

    given = False

    def __call__(self, parser, namespace, values, option_string=None):
        if self.given:
            parser.error(f"{option_string} was given more than once.")
        self.given = True
        setattr(namespace, self.dest, values)


def read_playbook(path):
    """Return (opening prose lines, [(number, text block)], reply line) as the worklist rule splits them."""
    prose, steps, current, reply, in_step = [], [], None, "", False
    for line in path.read_text(encoding="utf-8").split("\n"):
        match = STEP.match(line)
        if line.startswith(REPLY):
            reply = line.strip()
        elif match and not reply:
            current, in_step = [match.group(2)], True
            steps.append((int(match.group(1)), current))
        elif current is None:
            if line.strip() and not line.startswith("#"):
                prose.append(line)
        elif line.startswith("#"):
            in_step = False
        elif in_step and line[:1] in ("", " ", "\t") and not reply:
            current.append(line.strip())
    return prose, [(number, " ".join(part for part in block if part)) for number, block in steps], reply


def step_loads(text):
    always, conditional = [], []
    for sentence in SENTENCE_END.split(text):
        target = conditional if OPENS_WITH_CONDITION.match(sentence) else always
        target.extend(LOAD.findall(sentence))
    always = list(dict.fromkeys(always))
    return always, [skill for skill in dict.fromkeys(conditional) if skill not in always]


def condition_sentences(text, skills):
    """The step's sentences that open with a condition and load one of `skills`, as the playbook words them."""
    return [sentence.strip().lstrip("- ") for sentence in SENTENCE_END.split(text)
            if OPENS_WITH_CONDITION.match(sentence) and set(LOAD.findall(sentence)) & set(skills)]


def step_text(path, wanted):
    """One step's lines as the playbook has them, sub-items included, or None when the step is absent."""
    block = None
    for line in path.read_text(encoding="utf-8").split("\n"):
        match = STEP.match(line)
        if match:
            if block is not None:
                break
            if int(match.group(1)) == wanted:
                block = [line]
        elif block is not None:
            if line[:1] not in ("", " ", "\t"):
                break
            block.append(line)
    return "\n".join(block).rstrip() if block else None


def regime(playbook, manifest):
    """Which sentences of a step bind. Only outcome-first playbooks allow another route to the outcome."""
    always = "Every prohibition, authorization limit, and confidentiality rule in a step binds."
    if playbook in manifest["outcome_first"]:
        return ("Outcome-first playbook: each step's bold outcome and its defining sentence bind. The step's other sentences "
                "are a default route, and another route that reaches the outcome with evidence is fine. " + always)
    return "Follow each step of this playbook as written. A script or another agent may read its output. " + always


def playbook_path(playbook):
    path = MODE / "playbooks" / f"{playbook}.md"
    if not re.fullmatch(r"[a-z0-9-]+", playbook) or not path.is_file():
        known = sorted(found.stem for found in (MODE / "playbooks").glob("*.md"))
        raise SystemExit(f"plan.py: unknown playbook {playbook!r}. Known: {', '.join(known)}.")
    return path


def render_step(args, manifest):
    path = playbook_path(args.playbook)
    text = step_text(path, args.step)
    if text is None:
        raise SystemExit(f"plan.py: {args.playbook} has no step {args.step}.")
    entry = manifest["playbooks"].get(args.playbook, {})
    tiered = entry.get("tiered", False)
    if tiered and args.route is None:
        raise SystemExit(f"plan.py: {args.playbook} is routed, so --step needs --route with the route the plan printed.")
    joined = dict(read_playbook(path)[1])[args.step]
    out = [f"{args.playbook} step {args.step}, from {display_path(path)}", ""]
    if tiered and args.route == "lightweight":
        out += ["Lightweight route: do this step's work yourself. The exception is implementation, which goes to a delegate unless the spawn rule in references/delegation.md keeps it with you. Skip the step's other sentences that delegate work or spawn a design panel, or load a skill the plan did not list. Keep its outcome, its checks, its commands, and the independent scrutiny the plan lists. Before a push, references/routes.md still requires the `deslop` trigger. For a PR, it also requires the skills Opening a PR names."]
        if LOAD.search(joined):
            loads, conditional, _ = route_loads(joined, "lightweight", tiered, manifest)
            out.append("Loads this route keeps from this step: " + (", ".join(f"`{s}`" for s in loads) or "none") + ".")
            if conditional:
                out.append(WHEN_HOLDS + ", ".join(conditional))
        out.append("")
    elif tiered and args.route == "standard":
        panels = ", ".join(f"`{name}`" for name in manifest["panels"])
        out += [f"Standard route: the panels ({panels}) stay unloaded. Where this step names one, compare the options yourself and record them.", ""]
    out += [text, *([KEEP_COMMITS] if entry.get("changes_code") and RUN_PR.search(joined) else []), ""]
    if args.harness != "claude-code":
        out += [harness_note(args.harness), ""]
    gates = route_gates(manifest, args.playbook, args.route if tiered else "standard")
    out += ["gates, which still bind:", *render_gates(gates, args.harness), ""]
    out += [regime(args.playbook, manifest), "Mark the item completed only with its evidence."]
    return "\n".join(out)


def route_gates(manifest, playbook, route):
    changes_code = manifest["playbooks"].get(playbook, {}).get("changes_code", False)
    gates = []
    for gate in manifest["gates"]:
        if gate["applies"] == "code" and not changes_code:
            continue
        if playbook not in gate.get("playbooks", [playbook]):
            continue
        if route == "lightweight" and gate["id"] not in manifest.get("lightweight_gates", [gate["id"]]):
            continue
        gates.append({"id": gate["id"], "skill": gate.get("skill"), "run": gate.get("run"), "when": gate_timing(gate, route)})
    return gates


def gate_timing(gate, route):
    return gate["when"].get(route) or gate["when"]["all"]


def render_gates(gates, harness):
    return [f"- {gate['id']}: {load_phrase(gate['skill'], harness) if gate['skill'] else 'run `' + gate['run'] + '`'}, {gate['when']}."
            for gate in gates]


def step_name(text):
    match = BOLD.match(text)
    if not match:
        return text.split(".")[0]
    return re.sub(r"\s*\(.*\)", "", match.group(1)).rstrip(". ")


def outcome(text):
    """The bold outcome and its defining sentence."""
    match = BOLD.match(text)
    if not match:
        return SENTENCE_END.split(text, 1)[0]
    rest = text[match.end():].lstrip()
    return (match.group(0) + " " + SENTENCE_END.split(rest, 1)[0]).strip()


def parse_fact(value):
    level, _, evidence = value.partition(":")
    level, evidence = level.strip(), " ".join(evidence.split())
    if level not in LEVELS:
        raise SystemExit(f"plan.py: a fact is one of {', '.join(LEVELS)}, optionally followed by :evidence. Got {value!r}.")
    if level == "low":
        if not evidence:
            return "unknown", "recorded low with no evidence, so treated as unknown"
        text = evidence.lower().replace("\u2019", "'")
        named = [word for word in WORD.findall(text) if not word.isdigit() and word not in THIN_WORDS]
        if len(evidence.split()) < 2 or len(evidence) < 8 or NO_CHECK.search(text) or len(named) < 2:
            return "unknown", f"recorded low, but {evidence!r} does not say what was checked, so treated as unknown"
    return level, evidence


def table_route(facts):
    """Unknown context is not low risk. Intensive needs harm that is unclear or hard to undo."""
    raised = [name for name, (level, _) in facts.items() if level != "low"]
    if not raised:
        return "lightweight", "all five facts are low with evidence"
    harm = facts["consequence"][0] != "low"
    unclear = facts["uncertainty"][0] != "low"
    stuck = facts["reversibility"][0] != "low"
    if harm and (unclear or stuck):
        return "intensive", "consequence is not low and " + ("uncertainty" if unclear else "reversibility") + " is not low"
    return "standard", "not low: " + ", ".join(raised)


def default_endpoint(project):
    """The default endpoint that references/routes.md's Endpoint table gives `project`."""
    local = bounded(["git", "rev-parse", "--local-env-vars"], LOOKUP_SECONDS)
    if local.returncode is None:
        return "commits on a local branch once Git is available", "Git is not on PATH or did not answer", False
    env = {name: value for name, value in os.environ.items() if name not in local.stdout.split()}

    def git(*args):
        return bounded(["git", "-C", str(project), *args], LOOKUP_SECONDS, env)

    if git("rev-parse", "--git-dir").returncode != 0:
        return "commits on a first local branch after `git init`", "no Git repository", False
    urls = [line.split("\t", 1)[1].rsplit(" (", 1)[0] for line in git("remote", "-v").stdout.splitlines() if line.endswith(" (push)")]
    if not urls:
        return "commits on a local branch, with the branch and its diff command in the reply", "no remote", False
    deadline = time.monotonic() + LOOKUP_SECONDS
    hosts = {remote_host(url, deadline) for url in urls} - {None}
    if not hosts:
        return "a pushed branch, named in the reply", "no remote names a network host, so none takes a PR", False
    if shutil.which("origin"):
        return "reviewable PR", "a network remote and Origin found", True
    if "github.com" not in hosts:
        return "a pushed branch, named in the reply", "no remote is on github.com, and Origin is not on PATH", False
    if shutil.which("gh"):
        return "reviewable PR", "GitHub remote and gh found", True
    return "reviewable PR through a built-in PR tool, else a pushed branch named in the reply", "GitHub remote, no forge CLI on PATH", True


def bounded(argv, seconds, env=None):
    try:
        child = subprocess.Popen(argv, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                 text=True, env=env, start_new_session=True)
    except OSError:
        return subprocess.CompletedProcess(argv, None, "")
    with child:
        try:
            out = child.communicate(timeout=seconds)[0]
        except BaseException as error:
            with contextlib.suppress(ProcessLookupError, PermissionError):
                if hasattr(os, "killpg"):
                    os.killpg(child.pid, signal.SIGKILL)
                else:
                    child.kill()
            if isinstance(error, subprocess.TimeoutExpired):
                return subprocess.CompletedProcess(argv, None, "")
            raise
    return subprocess.CompletedProcess(argv, child.returncode, out)


def remote_host(url, deadline=None):
    if os.path.splitdrive(url)[0]:
        return None
    if "://" in url:
        try:
            parts = urlsplit(url)
            host = None if parts.scheme == "file" else parts.hostname
        except ValueError:
            return None
        ssh = parts.scheme in ("ssh", "git+ssh", "ssh+git")
    else:
        match = SCP_REMOTE.match(url)
        host, ssh = (match.group(1).lower() if match else None), True
    if host and ssh:
        host = ssh_hostname(host, time.monotonic() + LOOKUP_SECONDS if deadline is None else deadline)
    return "github.com" if host and (host == "github.com" or host.endswith(".github.com")) else host


def ssh_hostname(alias, deadline):
    """Resolve an ssh alias as gh does, with `ssh -G`, which prints the evaluated config and connects to nothing."""
    remaining = deadline - time.monotonic()
    if alias.startswith("-") or remaining <= 0:
        return alias
    found = re.search(r"^hostname (\S+)$", bounded(["ssh", "-G", "--", alias], remaining).stdout, re.M)
    return found.group(1).lower() if found else alias


def display_path(path):
    """The playbook path as a lead can use it on any machine."""
    return f'"${{PSTACK_SKILLS_ROOT:-<poteto-mode parent directory>}}/{path.relative_to(MODE.parent).as_posix()}"'


def load_phrase(skill, harness):
    if harness == "claude-code":
        return f"Call the Skill tool with `{skill}`"
    return f'read "${{PSTACK_SKILLS_ROOT:-<poteto-mode parent directory>}}/{skill}/SKILL.md" in full'


def harness_note(harness):
    return f"On this harness, \"Call the Skill tool with `<name>`\" means: {load_phrase('<name>', harness)}."


def raise_the_route(source):
    return "ask the user to raise the route" if source == "user" else "raise the route"


def pending(args, manifest, path, prose, endpoint):
    """No facts yet: the worklist opens first, and the facts are its first item. The gates of the lightest route bind already."""
    return {
        "playbook": args.playbook, "file": display_path(path), "full_read": False, "route": "pending", "regime": None,
        "route_source": "table", "route_reason": "no risk facts recorded yet", "tiered": True, "facts": {}, "warning": None,
        "opening": prose, "steps": [], "lightweight_worklist": None, "gates": route_gates(manifest, args.playbook, "lightweight"),
        "changes_code": manifest["playbooks"][args.playbook].get("changes_code", False),
        "scrutiny": None, "scrutiny_step": None, "reply": "", "reply_loads": [],
        "default_endpoint": endpoint[0], "default_endpoint_reason": endpoint[1],
    }


def route_loads(text, route, tiered, manifest):
    panels, keeps = set(manifest["panels"]), set(manifest["lightweight_keeps"])
    always, conditional = step_loads(text)
    held = [s for s in always + conditional if tiered and s in panels and route != "intensive"]

    def allowed(skills):
        return [s for s in skills if not (tiered and s in panels and route != "intensive") and not (route == "lightweight" and s not in keeps)]

    return allowed(always), allowed(conditional), held


def build(args, manifest, endpoint=None):
    """Build the plan. `endpoint` fixes the repository lookup, so a measurement does not depend on the machine."""
    path = playbook_path(args.playbook)
    entry = manifest["playbooks"].get(args.playbook, {})
    prose, steps, reply = read_playbook(path)
    tiered = entry.get("tiered", False)
    changes_code = entry.get("changes_code", False)
    found = endpoint or default_endpoint(args.project)
    shown = found[:2] if changes_code else NO_CHANGE_ENDPOINT
    facts, warning = {}, None
    if args.reason is not None and not args.raise_to:
        raise SystemExit("plan.py: --reason goes with --raise-to. Drop it, or raise the route.")
    if tiered:
        missing = [name for name in manifest["facts"] if getattr(args, name) is None]
        if args.user_route and args.raise_to:
            raise SystemExit("plan.py: pass --user-route or --raise-to, not both. The user's route wins, so tell the user why you would raise it.")
        if len(missing) == len(manifest["facts"]) and not args.user_route and not args.raise_to:
            return pending(args, manifest, path, prose, shown)
        if missing:
            raise SystemExit(f"plan.py: record all five facts, even when a route is named. Missing: {', '.join('--' + m for m in missing)}.")
        facts = {name: parse_fact(getattr(args, name)) for name in manifest["facts"]}
        table, why = table_route(facts)
        route, source = table, "table"
        if args.raise_to:
            if ROUTES.index(args.raise_to) < ROUTES.index(table):
                raise SystemExit(f"plan.py: the lead can raise the route, not lower it. The table gives {table}. Only the user lowers a route, with --user-route.")
            if not (args.reason or "").strip():
                raise SystemExit("plan.py: --raise-to needs --reason.")
            route, why, source = args.raise_to, args.reason, "lead"
        if args.user_route:
            route, source = args.user_route, "user"
            if ROUTES.index(route) < ROUTES.index(table):
                warning = (f"The user's route is below the table's, which gives {table} because {why}. "
                           "Tell the user which facts are not low before the first edit.")
            why = "the user set the route"
    else:
        given = [f"--{name}" for name in manifest["facts"] if getattr(args, name) is not None]
        if given:
            raise SystemExit(f"plan.py: {args.playbook} has one procedure, so it takes no risk facts. Drop {', '.join(given)}.")
        route, why, source = "standard", "this playbook has one procedure", "fixed"
        if args.user_route or args.raise_to:
            warning = "This playbook has one procedure, so the requested route does not apply."

    skips = entry.get("lightweight_skips", {}) if route == "lightweight" else {}
    planned = []
    for number, text in steps:
        loads, conditional, held = route_loads(text, route, tiered, manifest)
        named = [a or b for a, b in NAMED.findall(text)]
        uses = [] if route == "lightweight" else [s for s in dict.fromkeys(named) if s not in loads + conditional + held]
        planned.append({"number": number, "name": step_name(text), "outcome": outcome(text), "loads": loads,
                        "conditional": conditional, "conditions": condition_sentences(text, conditional), "uses": uses, "held_for_intensive": held, "skipped": skips.get(step_name(text)),
                        "runs_pr": changes_code and bool(RUN_PR.search(text))})

    gates = route_gates(manifest, args.playbook, route)
    scrutiny_step = entry.get("scrutiny_step") if changes_code else None
    return {
        "playbook": args.playbook, "file": display_path(path), "full_read": any(line.startswith(FULL_READ) for line in prose),
        "regime": regime(args.playbook, manifest),
        "route": route, "route_source": source, "route_reason": why, "tiered": tiered, "warning": warning,
        "facts": {name: {"level": level, "evidence": evidence} for name, (level, evidence) in facts.items()},
        "opening": prose, "steps": planned,
        "lightweight_worklist": entry.get("lightweight_worklist") if route == "lightweight" else None,
        "gates": gates, "changes_code": changes_code, "scrutiny_step": scrutiny_step,
        "scrutiny": (SCRUTINY_REMOTE if found[2] else SCRUTINY_LOCAL).format(wait="this item closes" if scrutiny_step else "the reply")
                    if changes_code else None,
        "reply": reply, "reply_loads": LOAD.findall(reply),
        "default_endpoint": shown[0], "default_endpoint_reason": shown[1],
    }


def render(plan, harness):
    out = [f"playbook: {plan['playbook']} ({plan['file']})"]
    out.append(f"route: {plan['route']} ({plan['route_source']}: {plan['route_reason']})")
    for name, fact in plan["facts"].items():
        out.append(f"  {name}: {fact['level']}" + (f" ({fact['evidence']})" if fact["evidence"] else ""))
    if plan["warning"]:
        out.append(f"warning: {plan['warning']}")
    out.append("")
    if plan["route"] == "pending":
        out += [f"Exit {PENDING_EXIT}: the plan is incomplete, with no route and no steps. In the opening item, record the five risk facts and rerun "
                "this script with --consequence, --reach, --uncertainty, --complexity, and --reversibility before any edit.", ""]
    worklist = plan["lightweight_worklist"]
    held = False
    tracked = [step for step in plan["steps"] if not worklist or any(step["name"] in item["covers"] for item in worklist)]
    upfront = list(dict.fromkeys(skill for step in tracked for skill in step["loads"])) if plan["changes_code"] else []
    if upfront:
        out.append("Before your first edit, in order:")
        out += [f"- {load_phrase(skill, harness)}" for skill in upfront]
        out.append("")
    harness_load = load_phrase("pstack-harness", harness)
    out.append("This output is not the worklist. If pstack-harness is not in your context, " + harness_load[0].lower() + harness_load[1:]
               + ". Then create these items in its carrier, in this order. Keep one in progress.")
    out.append(f"First item: `{plan['playbook']} playbook opening`. Record these fields in it:")
    out.append(f"   playbook: {plan['file']}")
    out.append("   start commit: the output of `git rev-parse HEAD`, or `no commits`")
    out.append(f"   route: {plan['route']} ({plan['route_source']})")
    out.append(f"   endpoint: the user's stated endpoint, else {plan['default_endpoint']} ({plan['default_endpoint_reason']})")
    out.append("   budget: what would make you change approach, such as two failed attempts on one premise")
    out.append(RUN_STATE)
    if plan["route"] == "pending":
        out.append("   risk facts: Record the five risk facts with evidence, as references/routes.md defines them.")
        out.append("   route selection: Rerun this script with those facts within this same item. Keep it in progress until the rerun "
                   "prints a route and steps. Then replace the pending worklist with the items it prints. Change no file before this item closes.")
        out += ["", "gates, which bind before the facts are recorded, at the lightest route's times:", *render_gates(plan["gates"], harness)]
        return "\n".join(out)
    if plan["full_read"] and not plan["steps"]:
        out.append(f"Then: Read {plan['file']} in full. It has no numbered steps.")
    elif plan["opening"]:
        out.append("   opening prose, kept with the first item: " + " ".join(plan["opening"]))
    if plan["lightweight_worklist"]:
        by_name = {step["name"]: step for step in plan["steps"]}
        out.append("Then these tracked outcomes:")
        for index, item in enumerate(plan["lightweight_worklist"], 1):
            covered = [by_name[name] for name in item["covers"] if name in by_name]
            numbers = ", ".join(str(step["number"]) for step in covered)
            out.append(f"{index}. {item['item']} (steps {numbers}). Outcomes: " + " ".join(step["outcome"] for step in covered))
            out += [ONLY_WHEN + sentence for step in covered for sentence in step["conditions"]]
            if any(step["runs_pr"] for step in covered):
                out.append(KEEP_COMMITS)
            if plan["scrutiny_step"] in item["covers"]:
                out.append(IN_ITEM_SCRUTINY + plan["scrutiny"])
                held = True
        for step in plan["steps"]:
            if step["skipped"]:
                out.append(f"   {step['name']}: `skipped: {step['skipped']}` only when that is true. Otherwise {raise_the_route(plan['route_source'])}.")
    elif plan["steps"]:
        if plan["full_read"]:
            out.append(f"Then: Read {plan['file']} in full.")
        out.append("Then one item per step:")
        for step in plan["steps"]:
            out.append(f"{step['number']}. {step['outcome']}")
            if step["runs_pr"]:
                out.append(KEEP_COMMITS)
            if step["loads"] and not plan["changes_code"]:
                out.append("   load: " + "; ".join(load_phrase(skill, harness) for skill in step["loads"]))
            out += [ONLY_WHEN + sentence for sentence in step["conditions"]]
            if step["uses"]:
                out.append("   also uses, as the step's text says: " + ", ".join(step["uses"]))
            if step["held_for_intensive"]:
                out.append("   intensive only: " + ", ".join(step["held_for_intensive"])
                           + f". Compare the options yourself and record them. {raise_the_route(plan['route_source']).capitalize()} when you cannot choose.")
            if step["name"] == plan["scrutiny_step"]:
                out.append(IN_ITEM_SCRUTINY + plan["scrutiny"])
                held = True
    if plan["route"] == "lightweight":
        out.append("Lightweight means direct work by the lead, no panel, and no investigation delegate. Implementation goes to a delegate unless the spawn rule in references/delegation.md keeps it with you.")
        out.append("If new evidence makes a fact material or unknown, rerun this script and expand the worklist before further edits.")
    out.append("")
    out.append("gates:")
    out += render_gates(plan["gates"], harness)
    if plan["scrutiny"] and not held:
        out.append("")
        out.append("Item before the reply, independent scrutiny: " + plan["scrutiny"].replace("this item closes", "the reply"))
    if plan["reply"]:
        out.append("")
        out.append("Last item, the reply. " + plan["reply"])
        if plan["reply_loads"]:
            out.append("   load: " + "; ".join(load_phrase(skill, harness) for skill in plan["reply_loads"]))
    if harness != "claude-code" and "call the skill tool" in "\n".join(out).lower():
        out += ["", harness_note(harness)]
    out.append("")
    if plan["regime"]:
        out.append(plan["regime"])
    if plan["steps"]:
        route = f" --route {plan['route']}" if plan["tiered"] else ""
        out.append(f"When a step starts, print its full text: rerun this script as `{plan['playbook']} --step <number>{route}`.")
        if plan["lightweight_worklist"]:
            out.append("Item numbers are not step numbers: when an item starts, print each step number in its parentheses.")
    out.append("Another review pass needs a named unresolved concern.")
    return "\n".join(out)


def directory(value):
    if not os.path.isdir(value):
        raise argparse.ArgumentTypeError(f"{value!r} is not an existing directory")
    return Path(value)


def main(argv=None):
    manifest = json.loads((MODE / "routes.json").read_text(encoding="utf-8"))
    parser = PlanParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter, allow_abbrev=False)
    parser.add_argument("playbook", help="Playbook id, such as feature or bug-fix")
    for name in manifest["facts"]:
        parser.add_argument(f"--{name}", metavar="LEVEL[:EVIDENCE]", action=Once,
                            help="low, material, or unknown, then a colon and one line saying what was checked")
    parser.add_argument("--user-route", choices=ROUTES, action=Once, help="The route the user asked for, in either direction")
    parser.add_argument("--raise-to", choices=ROUTES, action=Once, help="A higher route the lead chooses, with --reason")
    parser.add_argument("--reason", action=Once, help="Why the lead raises the route")
    parser.add_argument("--step", type=int, metavar="N", action=Once, help="Print the full text of step N and the route's gates")
    parser.add_argument("--route", choices=ROUTES, action=Once, help="With --step on a routed playbook, the route the plan printed")
    parser.add_argument("--harness", choices=("claude-code", "codex", "grok", "hermes", "other"), action=Once)
    parser.add_argument("--project", type=directory, action=Once, metavar="DIR", help="Directory to inspect for a repository and its remotes (default: the current directory)")
    parser.add_argument("--json", action="store_true")
    argv = sys.argv[1:] if argv is None else argv
    undecodable = next((arg for arg in argv if SURROGATE.search(arg)), None)
    if undecodable is not None:
        print(f"plan.py: {undecodable!r} is not valid UTF-8.", file=sys.stderr)
        return 2
    args = parser.parse_args(argv)
    harness_given = args.harness is not None
    args.harness = args.harness or "other"
    if args.step is None and args.route:
        parser.error("--route goes with --step. The full plan takes the risk facts and chooses the route.")
    if args.step is not None:
        plan_only = [f"--{name.replace('_', '-')}" for name in (*manifest["facts"], "user_route", "raise_to", "reason")
                     if getattr(args, name) is not None]
        if args.json:
            plan_only.append("--json")
        if plan_only:
            parser.error(f"--step prints one step of a plan already made. Drop {', '.join(plan_only)}.")
    elif args.project is None:
        try:
            args.project = Path.cwd()
        except FileNotFoundError:
            parser.error("the current directory no longer exists, so pass --project.")
    signal.signal(signal.SIGTERM, lambda signum, frame: sys.exit(128 + signum))
    try:
        if args.step is not None:
            text = render_step(args, manifest)
            status, route = 0, args.route
        else:
            plan = build(args, manifest)
            text = json.dumps(plan, indent=2) if args.json else render(plan, args.harness)
            status, route = PENDING_EXIT if plan["route"] == "pending" else 0, plan["route"]
    except SystemExit as error:
        if isinstance(error.code, str):
            print(error.code, file=sys.stderr)
            return 2
        raise
    leave_receipt(args, text, status, route)
    if not harness_given and not args.json:
        print(NO_HARNESS, file=sys.stderr)
    print(text)
    return status


def leave_receipt(args, text, status, route):
    """An eval run names a directory in PSTACK_PLAN_RECEIPTS. Each printed plan or step leaves one JSON file there, which
    the grader matches against the lead's tool results. With the variable unset or the directory missing, nothing happens.
    A failed write never changes stdout or the exit status."""
    directory = os.environ.get(RECEIPTS)
    if not directory or not os.path.isdir(directory):
        return
    now, pid = time.time_ns(), os.getpid()
    stem = f"{now:020d}-{pid}-{os.urandom(4).hex()}"
    receipt = {"schema": 1, "id": stem, "wall_ns": now, "pid": pid, "kind": "plan" if args.step is None else "step",
               "playbook": args.playbook, "step": args.step, "route": route, "json": args.json, "exit": status,
               "stdout": text, "stdout_sha256": hashlib.sha256(text.encode()).hexdigest()}
    temp = os.path.join(directory, f".{stem}.tmp")
    try:
        fd = os.open(temp, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o644)
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            json.dump(receipt, handle)
        os.replace(temp, os.path.join(directory, stem + ".json"))
    except OSError as error:
        with contextlib.suppress(OSError):
            os.unlink(temp)
        print(f"plan.py: receipt not written: {error.strerror or error}", file=sys.stderr)


if __name__ == "__main__":
    sys.exit(main())
