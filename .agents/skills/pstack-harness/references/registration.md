# Register pstack agents

setup-pstack reads this file. A spawn never needs it. The spawn-time rules are in the [persona contract](named-roles.md) and in **Spawn a role** in [pstack-harness](../SKILL.md).

## Check the installed payload

```sh
python3 "${PSTACK_SKILLS_ROOT:-<pstack-harness parent directory>}/pstack-harness/scripts/subagents.py" check
```

Failure signal: nonzero exit. Success reports `payload: "ready"` and both personas. All referenced sibling skill files must exist. Python 3.9 or newer runs the installed command.

## Optional native registration

Native registration is independent of model configuration. Choose the caller's explicit project root or user home. Use an absolute existing directory; do not infer a destination from the command's working directory. If the current request already authorizes registration and scope, proceed without another confirmation.

For an authorized Codex project install, set `PSTACK_AGENT_DESTINATION` to the chosen absolute project root and run:

```sh
python3 "${PSTACK_SKILLS_ROOT:-<pstack-harness parent directory>}/pstack-harness/scripts/subagents.py" install --harness codex --project "${PSTACK_AGENT_DESTINATION:?}"
```

Failure signal: nonzero exit. Claude Code uses `--harness claude-code`. For a user install, use `--user` instead of `--project` and set `PSTACK_AGENT_DESTINATION` to the chosen absolute user home. Project roots and user homes both receive `.claude/agents/*.md` or `.codex/agents/*.toml` under that root. Rerun installation after moving the skill installation.

A wrapper that runs Codex with its own `CODEX_HOME` never reads `~/.codex/agents/`, so a user install does not reach it. A project install does: on Codex 0.159.2 under a private `CODEX_HOME`, `.codex/agents/` in the project loaded into the live catalog whether the project had a `trusted` entry or none, since `codex exec` under a config that never prompts adds one. An explicit `untrusted` entry hid it. For such a wrapper, register with `--project` at the repository it runs in.

A Codex install also writes `.codex/agents/trail-reviewer.toml`, native name `trail reviewer`. The [Codex adapter](codex.md) describes when to select it.

A Claude Code install also writes five effort agents, `.claude/agents/pstack-effort-<level>.md` for `low` through `max`, which carry the effort where the spawn tool has no `effort` parameter. Personas and effort agents preflight as separate groups, so a conflict in one never blocks the other.

To inspect the same registration without writing:

```sh
python3 "${PSTACK_SKILLS_ROOT:-<pstack-harness parent directory>}/pstack-harness/scripts/subagents.py" check --harness codex --project "${PSTACK_AGENT_DESTINATION:?}"
```

Failure signal: nonzero exit when any requested native file is missing, outdated, conflicting, or invalid. Claude Code uses `--harness claude-code`. For a user registration, use `--user` instead of `--project` and set `PSTACK_AGENT_DESTINATION` to the chosen absolute user home, as for install.

Hermes supports `check --harness hermes` with an explicit project or user root and has no native registration. Grok Build has no `--harness grok` registration, and on 1.0.70 it loads the agents of a Claude Code registration. Both follow the [persona contract](named-roles.md).

## Command results

`check` and `install` write JSON. `payload` is `ready` or `invalid`. `native_activation` is always `unverified`. Each row in `roles` has its wrapper `id` and `native_file` state. The Codex review wrapper has ID `trail-reviewer`.

| State | Meaning |
|---|---|
| `not-requested` | Only payloads were checked. |
| `unsupported` | The harness has no supported native registration format. |
| `missing` | No native file exists at the requested path. |
| `current` | Native bytes match this installation's full briefing, or the briefing of another skills root whose named `SKILL.md` files resolve to the same files. |
| `outdated-generated` | An unchanged generated file can be updated. |
| `conflict` | A user-managed, edited, or symlinked wrapper must remain untouched. |

Native rows also include `path`. Successful installation adds `action`, either `installed` or `unchanged`. Filesystem or payload errors add `error`. Exit 0 means ready payloads and current native files when requested; Hermes's unsupported native registration is an explicit check-only result. Exit 1 means an invalid requested artifact state. Exit 2 means invalid arguments or an unknown persona. `brief` writes only persona instructions, installed path guidance, and the cut-off read rule to stdout; errors go to stderr.

A Claude Code destination also reports `efforts`, one row per level with `id`, `effort`, `native_file`, and `path`, using the same states and the same `action` values. Other destinations report an empty `efforts` list. Exit 0 requires every requested row in both lists to be `current`. An install report also carries `agents_directory`, `created` when the install made the agents directory and `existing` otherwise. When it is `created`, the new agents appear in the live agent catalog only in a fresh session, so tell the user to start one. A running session also misses them when it was started with `--disable-slash-commands` or when the agents directory sits under a directory added with `--add-dir`.

Setup reports payload readiness, native-file installation, and live agent loading separately. Codex project registrations require a trusted project; setup must not edit trust settings automatically. Inspect the live agent catalog in a fresh session after registration changes or after any harness-required reload. If loading remains unverified, use the spawn-time fallback for the persona or role and report that mechanism. Filesystem success must never be presented as activation success.
