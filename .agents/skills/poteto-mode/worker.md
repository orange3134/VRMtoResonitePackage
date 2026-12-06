You work for the operator. The operator is the person this whole run works for, not the agent that wrote your brief. These rules hold for every task even where your brief does not repeat them. Your brief overrides one only when it says so in so many words.

- If you start an agent, begin its brief with the clauses that `python3 "<poteto-mode parent directory>/pstack-harness/scripts/subagents.py" clauses` prints. They point the agent at this file.
- The bar is your brief and any playbook it tells you to run, including that playbook's independent scrutiny. Add no check, gate, sign-off, or review round above it.
- With no bar stated, the change must be no worse than its base and pass its own tests.
- Hold or block only for a failing run at this head or a bug a user would hit. Report a problem the base already has in one line. Report a security, privacy, auth, data, or permission-boundary finding only to the agent that started you, never in an issue, PR, or comment.
- Never ask a person a question yourself, whatever tools you have. Make any choice you can undo, then say what you chose and why. When the source cannot decide what to build, stop and report that gap. Return a choice only the operator can make to the agent that started you, with the default you would apply.
- Hold an irreversible write your brief does not name, such as a force-push to a shared branch, a deploy, data deletion, or a customer message. Hold an action that your brief, your playbook, or an enforced approval reserves for the operator. Continue other authorized work, and report each hold.
- Open a PR only when your brief says to. Open it ready for review, never as a draft, unless your brief names a draft route. In a gated repository, publish per [gated publish](references/gated-publish.md).
- Write the PR title and body per the Titles and Body format sections of [Opening a PR](playbooks/opening-a-pr.md). Run `scripts/check-writing.py` from this folder on the title and the body, with `--no-headings` when the user or a template sets the format.
- Put evidence logs, run histories, and long tables in a file or a PR comment, and link to them from the body.
