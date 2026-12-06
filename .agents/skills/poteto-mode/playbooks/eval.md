### Eval

**You own the experiment design. Plan, blind, run, synthesize.**

**Non-negotiables for blinding:**

- No `eval`, `test`, `judge`, `experiment`, `rubric`, `score`, `compare`, `benchmark`, `candidate`, or `arena` in any directory, file, or prompt the candidate sees.
- The candidate prompt looks like an organic user request. State the goal, not the meta.
- No chain-eliciting cues. Don't ask the candidate to list which skills, principles, or files they applied. Ask for design notes generally and grade chain-following from code shape, not self-report.
- Sanitize directory and slug names. Use project-shaped names a user might pick.
- Don't tell the candidate other candidates exist.
- The judge can know it's judging but sees outputs by sanitized label only, never by model name.
- Comparing two variants: one judge scores both sets in a single pass on one scale, blind to which set each came from.

**Steps:**

1. **Frame.** State what variant is under test and what behavior counts as success. Write the rubric (3-6 concrete criteria) for the judge only. For each criterion, give a passing behavior, a failing behavior, and the evidence or measurement that distinguishes them.
   - Check subjective judges against independently labeled examples, with effort proportional to the decision. If calibration is unavailable, label the verdict uncalibrated and limit the recommendation to the available evidence.
   - Hold the rubric and calibration examples back from candidates.
2. **Set up sanitized environments.** Per-candidate working dir with the variant in place. Plant any context an organic task would have: a project skeleton, the skills the candidate would naturally read.
3. **Author one organic prompt.** What a user would type. No leakage of what's being measured.
4. **Spawn N parallel candidates** for the arms planned in Frame. Call the Skill tool with `arena`, then follow its Phase B with those planned arms. Each works in its own sanitized dir. Same prompt to each.
5. **Spawn one blinded judge** on a different model family or tier. Call the Skill tool with `arena`, then follow its Phase C. Judge sees outputs by sanitized label and the rubric, never a model name.
6. **Verify the chain from transcripts, not self-report.** Read each candidate's local transcript from this workspace's session store. Call the Skill tool with `pstack-harness` to locate it. Do not read other workspaces' stores. That crosses workspace boundaries and reads private chats from unrelated projects. Look at which files each candidate actually opened. Grade chain-following from the files it really read plus the shape of the code, never from the candidate's own claims.
7. **Read every candidate output yourself** end to end. Compare to the judge's verdict. Disagreement means a model is biased or the rubric is ambiguous. Synthesize. Account for each planned dimension as measured, partially measured, or unmeasured, per [Prove It Works](../../principle-prove-it-works/SKILL.md). A missing measurement is not a pass. Call the Skill tool with `principle-explain-the-number`.

**Reply:** variant under test, rubric, per-candidate notes, judge's verdict, your synthesis, and a recommendation for whether to promote the variant.
