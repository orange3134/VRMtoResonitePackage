# Delegate a playbook unit

**Spawn rule.** On every route, delegate implementation by default. Two exceptions keep it with you, and you record which one applies:
- Work tied to a live environment: driving a UI, restarting a service, or debugging a live process.
- A trivial edit, meaning one edit to one file with no new logic to work through, such as a one-line change whose test you already wrote.

Spawn any other delegate when separate ownership advances independent work or resolves a named uncertainty. Otherwise do that work yourself. The models config picks a delegate's model and effort. It never decides whether to delegate. The lightweight route spawns no investigation delegate and no panel. Record the reason for each spawn. Keep a reviewer on a model at or above your own tier.

Before each spawn, read [unattended runs](unattended.md) and carry the run's attended or unattended state into the brief. The delegate takes that state from its brief, not its own tools.

**Use the `poteto-agent` persona for any subagent you spawn inside a playbook step**. The main conversation runs the playbook itself.
- The persona sets the subagent's instructions. The playbook step names a role in the models config, which sets the subagent's model and effort. Call the Skill tool with `pstack-harness`, then follow its **Spawn a role** section to turn the persona, model, and effort into this CLI's spawn call. This skill and `poteto-agent` preserve the same wrapper instructions.
- Routed skills (`how`, `why`, `interrogate`, `swarm`) choose their own persona. Respect it.
- For a narrow role whose output cannot land in the project, such as a judge, a reviewer, or a design runner, name the role and the files it reads in the brief, and put in it every rule from this suite it needs.

**Defaults for every spawn.** Pass file pointers, not inlined context. Call the Skill tool with `principle-guard-the-context-window`.
- Each spawn names one role from the models config. Code delegates tier by difficulty. They take the playbook's role (`feature`, `refactoring`, `bug-fix`, `perf-issue`, or `hillclimb`), and the hardest changes (cross-cutting design, gnarly concurrency, subtle algorithms) take `hardest tasks`, whether the task needs judgment on vague intent or is a precisely specified sequence of steps to execute to the letter. Prose and judgment take `judgment and prose`. Independent verdicts and reviews take `trail reviewer`, except a swarm worker that runs something, which the **swarm** skill puts on `swarm workers`. A read-only scan, parse, or watcher that returns a reduced finding takes `routine`. Any other spawn takes `default`.

**Pass the source, not a summary.** Write text that exists only in the conversation verbatim to a file, and pass it as `--source`. Put your notes after the source, each rule or test marked `quoted` with its sentence, `current behavior` with its file or test, or `inferred`.

Start each brief with the required clauses from `python3 "${PSTACK_SKILLS_ROOT:-<poteto-mode parent directory>}/pstack-harness/scripts/subagents.py" clauses`. Pass `--failing-test-first` when a Bug fix delegate lands the reproducer before the repair. Then add scope and judgment.
- Every brief that authorizes commits requires deslop's [Before each commit](../../deslop/SKILL.md#before-each-commit) check at the run's cleanup cadence, with one evidence reference per checked scope, and the preserve check: `python3 "${PSTACK_SKILLS_ROOT:-<poteto-mode parent directory>}/pstack-harness/scripts/preserve.py" --since <start commit>` with the start commit named in the brief, its last output returned per commit, and each failure fixed or, where the playbook allows an automatic-mode waiver, covered through `--reasons <file>` with the file returned. Follow [preservation modes](#preservation-modes) when a repository command is required. It names the branch off trunk to commit on, and it forbids committing credential files such as `.env` or the user's own notes and data they did not ask to version. A project with no repository yet has no trunk, so its brief names no branch.

You own every subagent's work. Review the diff and write your own summary. A second opinion is the same prompt against a different model. After you merge or abandon a delegate's work, follow **Remove a writer's worktree** in [Delegation and isolation](../../pstack-harness/references/delegation.md).

**Fresh subagents by default.** Give a fix round, a follow-up, a retry, or the next queue item to a fresh subagent with the original brief, every later directive, and the prior agent's report and branch. Resume an existing subagent only when the work needs state that lives in it and is costly to move: its checkout, its uncommitted changes, or a process it still runs.

## Preservation modes

The preserve script needs `python3` 3.9 or newer. When the script cannot start for that reason, run the project's own test command, confirm with `git diff --stat <start commit>` that no earlier test file changed, and say in the reply that the preserve gate did not run and why. Never report the gate as passed.

When the script reports no Python test files, run the start commit's test files unedited with the project's own runner, and report that run as the gate.

A repository task that requires its own selection or execution setup uses `--command <argv...>`. The selected command must pass before a commit.

A playbook that permits an automatic-mode waiver uses `--reasons <file>`, one block per failure cause. Use this route only when automatic execution already meets the repository's required test task. When a required repository command needs a waiver, keep its selection and report preservation pending.
