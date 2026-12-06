### Perf issue

**You own the measurement story.** Tie every fix to a measurement, don't read source instead of measuring.

For sustained improvement against a metric rather than a one-off fix, use the Hillclimb playbook (`playbooks/hillclimb.md`). Route per [routes](../references/routes.md). On the lightweight route, trace and plan the fix yourself.

1. **Baselined.** A trace from the matching surface records the slowness as a number you trust. Capture a baseline trace via the matching control skill. Call the Skill tool with `benchmark-checklist` to vet the baseline and each later number. Call the Skill tool with `principle-explain-the-number`.
2. **Hypothesized.** Each candidate fix names the mantra it applies and the trace signal that supports it. Trace the code to ground hypotheses. Don't claim a perf ceiling without running it first.
   Treat the mantras as hypothesis generators. Admit an attempt only when the trace shows its supporting signal.
   Try the performance mantras in order, cheapest first:
   1. Don't do it. Stop work whose result nothing uses rather than cheapening it. Call the Skill tool with `how` to prove the work is deletable. A trace shows cost, not whether the work is needed.
   2. Do it, but don't do it again. Cache only when the same computation or fetch repeats on identical inputs. Name what invalidates the result before claiming the win.
   3. Do it less.
   4. Do it later.
   5. Do it when they're not looking. When moving work away from the interactive moment, measure the interactive path, not total work done.
   6. Do it concurrently. Before duplicating work to take the fastest result, require a trace that shows the wait dominates and the system has headroom.
   7. Do it cheaper. Add an indirection hop only when it removes more from the critical path than it adds.

   When an earlier mantra meets the target, stop.
3. **Fixed without regression.** The fix is in, the tests that must keep passing still pass, and a post-fix trace exists. Plan the fix from the trace. Before the first change, record a green run of the tests that must keep passing. Rerun them after each fix, and revert a faster result that changes output. If the fix crosses two or more source files and admits several plausible shapes, call the Skill tool with `architect` first on the intensive route, and compare the shapes yourself on the standard route. Delegate implementation to a subagent on the `perf-issue` role unless [delegation](../references/delegation.md)'s spawn rule keeps it with you. Call the Skill tool with `pstack-harness`, then follow its **Spawn a role** section to resolve the role. Review the diff. Capture a post-fix trace. Call the Skill tool with `principle-sequence-verifiable-units`. Verify each attempt before trying the next.
4. **Compared.** Baseline and post-fix artifacts have been parsed and diffed, the delta is a number, and the start commit's tests pass unedited against the fix. No failure is allowed: a faster result that fails an earlier test changed output and is reverted. Parse and compare the artifacts (JSON to sqlite, diff). "Inconclusive" or wrong-surface is not a pass. Flag it. Then give the independent reviewer both artifacts.
5. **Published.** The PR cites the measurement, or the reply does when the endpoint stops short of a pull request. Run **Opening a PR**.

**Reply:** baseline number, post-fix number, delta, artifact path.
