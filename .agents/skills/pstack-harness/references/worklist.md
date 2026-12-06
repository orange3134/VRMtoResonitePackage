# Track a worklist

**Track a worklist.** The worklist is an ordered collection of items with `pending`, `in progress`, `completed`, or `skipped: <reason>` state. State the complete initial list before starting, keep at most one item in progress, and update it when an item changes state or the list changes.

Choose its carrier by capability, never by a remembered product-specific name:

1. Inspect the tools and channels already exposed in the live session. Prefer a native structured capability whose description says it creates or updates task, plan, or work-item state. Goal lifecycle tools are not work tracking unless the user explicitly asked to create a goal.
2. Tools can arrive deferred under tool search. Load each listed deferred tool whose name says it tracks tasks, plans, or todos by that exact name, because on Claude Code 2.1.334 a semantic query for work tracking returned unrelated tools twice. Make one semantic query only when the session lists no deferred names.
3. If structured tracking is available, use it. If discovery finds none or any call is rejected, stop trying that carrier for the rest of the task. Publish and maintain the same worklist through the harness's normal progress-update channel, using commentary when that channel exists. Both are native carriers of the same contract. On that channel, post the worklist as a numbered list with each item's state, and re-post it when an item changes state or the list changes.

Ordinary capability variation needs no warning, apology, or "fallback" announcement. Report the current worklist, not the plumbing that carries it.
