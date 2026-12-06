import { execFileSync } from "node:child_process";
import { parseArgs } from "node:util";
import { isDeepStrictEqual } from "node:util";

const workflowPath = /^\.github\/workflows\/[^/]+\.ya?ml$/i;
const ciPath = /^(?:(?:\.github\/workflows|\.circleci|\.buildkite|\.gitlab\/ci|\.azure-pipelines|ci)\/|(?:\.gitlab-ci|\.travis|\.drone|\.woodpecker|azure-pipelines|bitbucket-pipelines|appveyor|cloudbuild|buildspec)\.ya?ml$|Jenkinsfile(?:\.[^/]+)?$)/i;

function git(...args: string[]) {
  return execFileSync("git", args, { encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
}

function lineCounts(diff: string) {
  const stats = diff.split("\0").slice(0, -1);
  const lines = new Map<string, [string, string]>();
  for (let i = 0; i < stats.length; i++) {
    const [, added, removed, path] = /^(\d+|-)\t(\d+|-)\t([\s\S]*)$/.exec(stats[i])!;
    if (!path) i += 2;
    lines.set(path || stats[i], [added, removed]);
  }
  return lines;
}

function testMatch(path: string) {
  if (/(^|\/)(?:tests?|specs?|__tests__|__specs__)\//i.test(path)) return "test/spec directory";
  if (/(^|\/)(?:test_[^/]+|[^/]+[._-](?:test|tests|spec))(?:\.[^/.]+)+$/i.test(path)) {
    return "test/spec filename";
  }
  if (/(^|\/)[^/]+(?:Test|Tests|Spec)\.[^/.]+$/.test(path)) return "Test/Spec filename";
}

function code(value: string) {
  return "`" + value.replace(/[`\x00-\x1f\x7f]/g, c => JSON.stringify(c).slice(1, -1).replace("`", "\\u0060")) + "`";
}

function fields(value: unknown): Record<string, unknown> {
  if (value && typeof value === "object" && !Array.isArray(value)) {
    return value as Record<string, unknown>;
  }
  return {};
}

function triggers(value: unknown): Record<string, unknown> {
  if (typeof value === "string") return { [value]: null };
  if (Array.isArray(value)) return Object.fromEntries(value.map(event => [event, null]));
  return fields(value);
}

function changes<T>(before: T[], after: T[]) {
  const remaining = [...after];
  const removed = before.filter(item => {
    const index = remaining.findIndex(other => isDeepStrictEqual(item, other));
    if (index === -1) return true;
    remaining.splice(index, 1);
    return false;
  });
  return { removed, added: remaining };
}

function workflow(ref: string, path: string) {
  const value = Bun.YAML.parse(git("show", `${ref}:${path}`));
  if (value === null || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("Expected a workflow mapping");
  }
  return fields(value);
}

function workflowChanges(before: Record<string, unknown>, after: Record<string, unknown>) {
  const facts: string[] = [];
  const events = changes(Object.entries(triggers(before.on)), Object.entries(triggers(after.on)));
  const jobsBefore = fields(before.jobs);
  const jobsAfter = fields(after.jobs);
  const jobs = changes(Object.keys(jobsBefore), Object.keys(jobsAfter));
  for (const direction of ["added", "removed"] as const) {
    for (const [event, filters] of events[direction]) {
      const details = filters == null ? "" : " " + code(JSON.stringify(filters));
      facts.push(`trigger ${direction} ${code(event)}${details}`);
    }
    for (const job of jobs[direction]) facts.push(`job ${direction} ${code(job)}`);
  }
  for (const job of new Set([...Object.keys(jobsBefore), ...Object.keys(jobsAfter)])) {
    const { steps: stepsBefore, ...configBefore } = fields(jobsBefore[job]);
    const { steps: stepsAfter, ...configAfter } = fields(jobsAfter[job]);
    if (Object.hasOwn(jobsBefore, job) && Object.hasOwn(jobsAfter, job) && !isDeepStrictEqual(configBefore, configAfter)) {
      facts.push(`job changed ${code(job)}`);
    }
    const identity = (step: unknown) => {
      const { id, name, uses, run } = fields(step);
      return id ?? name ?? uses ?? run;
    };
    const previous = Array.isArray(stepsBefore) ? stepsBefore : [];
    const current = Array.isArray(stepsAfter) ? stepsAfter : [];
    const remaining = new Set(current.keys());
    const positions = previous.map(step => {
      const index = current.findIndex((other, i) => remaining.has(i) && isDeepStrictEqual(step, other));
      remaining.delete(index);
      return index;
    });
    let removed = 0;
    let lastPosition = -1;
    let reordered = false;
    for (const [i, step] of previous.entries()) {
      let position = positions[i];
      if (position === -1) {
        const label = identity(step);
        if (typeof label === "string") {
          position = current.findIndex((other, j) => remaining.has(j) && identity(other) === label);
          if (position !== -1) {
            remaining.delete(position);
            facts.push(`job ${code(job)} step changed ${code(label)}`);
          }
        }
        if (position === -1) {
          removed++;
          continue;
        }
      }
      if (position < lastPosition) reordered = true;
      lastPosition = position;
    }
    if (reordered) facts.push(`job ${code(job)} step order changed`);
    if (remaining.size || removed) {
      facts.push(`job ${code(job)} steps +${remaining.size} / -${removed}`);
    }
  }
  return facts;
}

function main() {
  const { positionals, values } = parseArgs({
    allowPositionals: true,
    options: { "ci-path": { type: "string", multiple: true } },
  });
  if (positionals.length < 1 || positionals.length > 2) {
    throw new Error("Usage: bun pr-diff-cost.ts <base> [head] [--ci-path <repo-relative file or directory>]");
  }
  const [base, head = "HEAD"] = positionals.map(ref =>
    git("rev-parse", "--verify", "--end-of-options", `${ref}^{commit}`).trim()
  );
  const mergeBase = git("merge-base", base, head).trim();
  const diff = ["--no-ext-diff", "--no-textconv", "-z", mergeBase, head, "--"];
  const status = git("diff", "--name-status", "--find-renames", ...diff).split("\0").slice(0, -1);
  const lines = lineCounts(git("diff", "--numstat", "--find-renames", ...diff));
  let linesWithoutRenames: typeof lines | undefined;

  const matched: string[] = [];
  const unknownCi = new Set<string>();
  const actions: string[] = [];
  let addedFiles = 0, removedFiles = 0, addedLines = 0, removedLines = 0, binaryFiles = 0;
  const isCi = (path: string) => ciPath.test(path) || values["ci-path"]?.some(input => {
    const prefix = input.replace(/^\.\//, "").replace(/\/$/, "");
    return path === prefix || path.startsWith(prefix + "/");
  });

  for (let i = 0; i < status.length;) {
    const kind = status[i++][0];
    const path = status[i++];
    const oldPath = kind === "A" ? "" : path;
    const newPath = kind === "D" ? "" : kind === "R" ? status[i++] : path;
    const oldMatch = testMatch(oldPath);
    const newMatch = testMatch(newPath);
    if (oldMatch || newMatch) {
      addedFiles += Number(!oldMatch && !!newMatch);
      removedFiles += Number(!!oldMatch && !newMatch);
      matched.push(oldPath === newPath
        ? `${code(path)} (${newMatch})`
        : [oldMatch && `${code(oldPath)} (${oldMatch})`, newMatch && `${code(newPath)} (${newMatch})`].filter(Boolean).join(" → "));
      const pathCounts = kind === "R" && (!oldMatch || !newMatch)
        ? (linesWithoutRenames ??= lineCounts(git("diff", "--numstat", "--no-renames", ...diff))).get(newMatch ? newPath : oldPath)
        : lines.get(newPath || oldPath);
      const [added, removed] = pathCounts!;
      binaryFiles += Number(added === "-" || removed === "-");
      if (newMatch && added !== "-") addedLines += Number(added);
      if (oldMatch && removed !== "-") removedLines += Number(removed);
    }
    for (const ci of new Set([oldPath, newPath].filter(Boolean))) {
      if (!workflowPath.test(ci)) {
        if (isCi(ci)) unknownCi.add(ci);
        continue;
      }
      const added = ci !== oldPath;
      const removed = ci !== newPath;
      try {
        const before = added ? {} : workflow(mergeBase, ci);
        const after = removed ? {} : workflow(head, ci);
        const facts = workflowChanges(before, after);
        const summary = added ? "workflow added" : removed ? "workflow removed" : "workflow changed";
        actions.push(`${code(ci)} ${[summary, ...facts].join(", ")}`);
      } catch {
        unknownCi.add(ci);
      }
    }
  }

  if (matched.length) {
    const binary = binaryFiles ? ` (${binaryFiles} without text line counts)` : "";
    console.log(`Tests: files +${addedFiles} / -${removedFiles}, lines +${addedLines} / -${removedLines}${binary}. Path heuristic matched ${matched.join(", ")}.`);
  }
  for (const action of actions) console.log(`CI: ${action}.`);
  if (unknownCi.size) console.log(`CI config changed: ${[...unknownCi].map(code).join(", ")}.`);
}

main();
