# Claude Code adapter

Observed circa 2026-09. Verify these hints against the live session and prefer its tools and help.

Pass `model`. Pass a resolved effort level as `effort` when the spawn tool lists that parameter. It applies under `general-purpose` and under a native persona, and it overrides an agent's own effort. A `fork` ignores it. Otherwise a `pstack-effort-<level>` agent carries the level and takes the `model` you pass.

| resolved effort | no persona | a pstack persona |
|---|---|---|
| a level, and the spawn tool lists `effort` | `general-purpose`, with `effort` | the persona per the [persona contract](named-roles.md), with `effort` |
| a level, no `effort` parameter, and `pstack-effort-<level>` is in the live agent catalog | `pstack-effort-<level>` | `pstack-effort-<level>`, with the persona's complete briefing at the top of the prompt |
| a level, and neither carrier | `general-purpose` | the persona per the persona contract |
| `inherit-parent` | `general-purpose` | the persona per the persona contract |

Always name an agent type, from this table or `fork`. A spawn under any named type other than `fork` starts fresh. Use `fork` only as the [fork restrictions](roles.md#fork-restrictions) allow.

A delegate's own spawns inherit the delegate's effort, so a nested spawn with an `inherit-parent` effort runs at the delegate's level, not the top session's.

**Wait for a child.** A spawned agent runs in the background by default. Its completion notification starts your next turn and carries its report. A child that fails notifies you too, with the error and its last output.
- So when every remaining task belongs to a running child, end the turn. If a playbook or skill step orders that turn's reply, as an audit tick does, that step alone decides the reply, whether it names the content or orders no reply text. Otherwise say in one line what is running. Each child notifies you on its own, so handle each notice and end the turn again while others run.
- Never report what a child concluded before its notification arrives. A side effect you read yourself, such as its pushed head or opened PR, is yours to report.
- Stop a child you no longer need with `TaskStop`.
- The [shared wait rule](delegation.md) says what you may do while a child runs.

## Wait for a change

Apply [wait for a change, not a tick](shell-and-processes.md#wait-for-a-change-not-a-tick) to these tools:
- Run a command that ends within the Bash tool's timeout in the foreground. Run a longer one in the background, because its completion notification starts your next turn. Never read its output file while it runs.
- A Monitor wakes you on every line its command prints. Make that command print only state changes, failures, and the final result. When it wraps a watcher that prints progress, filter the progress out, keep every terminal and failure line, and end with a line that carries the watcher's exit code, because a filter such as `grep` replaces that code with its own.

## Invocation and effort hints

`Task` tool (custom agents from `.claude/agents/` spawn by name); `model` takes short aliases

See the [effort table above](#claude-code-adapter). A spawn with an `inherit-parent` effort, or with neither carrier, runs at the session effort (`--effort`, `effortLevel`) only when its model is the session's model. On another model it runs at the level Claude Code keeps for that model, or that model's default. Report that level as unknown unless you observed it

## Writer isolation

Per the Claude Code worktree docs read on 2026-11-12, a subagent's `isolation: worktree` branches from the repository's default branch unless the `worktree.baseRef` setting is `head`. So whenever a writer must start from any other commit, pushed or not, such as your branch or a parent PR's branch, make its worktree with `git worktree add` at the commit its brief names.

On 2.1.334, `isolation: worktree` puts the child's worktree under `.claude/worktrees/` in the checkout. If the repository does not ignore `.claude/worktrees/`, append it to `"$(git rev-parse --git-common-dir)/info/exclude"` before the spawn. Otherwise the worktree shows as untracked, and `save-diff.py` exits 1 when you read your own diff.
