import {
  type BudgetedBlocks,
  type BudgetedLemmas,
  byText,
  type Drawn,
  hasSubtreeMark,
  LEMMA_NODES,
  type LemmaGraph,
  PROOF_BLOCKS,
  type RootDrawn,
  type Trust,
} from "../ir.ts";

function cutChildren(graph: LemmaGraph, kept: ReadonlySet<string>): Map<string, number> {
  const hidden = new Map<string, number>();
  for (const node of kept) {
    const lemma = graph.lemmas.get(node);
    if (!lemma) continue;
    let cut = 0;
    for (const edge of lemma.to) {
      if (!kept.has(edge.name)) cut++;
    }
    if (cut > 0) hidden.set(node, cut);
  }
  return hidden;
}

export function budgetLemmas(input: {
  graph: LemmaGraph;
  trust: Trust;
  limit?: number;
}): BudgetedLemmas {
  const { graph, trust, limit = LEMMA_NODES } = input;
  const kept = new Set<string>([graph.target]);
  for (const entry of trust.paths) {
    for (const node of entry.path) kept.add(node);
  }

  const parent = new Map<string, string | undefined>([[graph.target, undefined]]);
  const bfsOrder: string[] = [graph.target];
  for (let i = 0; i < bfsOrder.length; i++) {
    const cur = bfsOrder[i];
    const lemma = graph.lemmas.get(cur);
    if (!lemma) continue;
    for (const next of lemma.to.map((e) => e.name).sort(byText)) {
      if (parent.has(next)) continue;
      parent.set(next, cur);
      bfsOrder.push(next);
    }
  }

  for (const [name, ownDoubts] of trust.own) {
    if (ownDoubts.length === 0 || !parent.has(name)) continue;
    let cur: string | undefined = name;
    while (cur !== undefined) {
      kept.add(cur);
      cur = parent.get(cur);
    }
  }

  const filled: string[] = [];
  let frontier = [graph.target];
  const visited = new Set<string>([graph.target]);
  while (frontier.length > 0 && kept.size < limit) {
    const nextLevel = new Set<string>();
    for (const node of frontier) {
      const lemma = graph.lemmas.get(node);
      if (!lemma) continue;
      for (const edge of lemma.to) {
        if (!visited.has(edge.name)) nextLevel.add(edge.name);
      }
    }
    const sorted = [...nextLevel].sort(byText);
    for (const node of sorted) {
      visited.add(node);
      if (kept.size < limit && !kept.has(node)) {
        kept.add(node);
        filled.push(node);
      }
    }
    frontier = sorted;
  }

  const order = [...filled];
  let hidden = cutChildren(graph, kept);
  let best = { drawn: kept.size + hidden.size, filled: filled.length };
  while (kept.size + hidden.size > limit) {
    const last = filled.pop();
    if (last === undefined) break;
    kept.delete(last);
    hidden = cutChildren(graph, kept);
    if (kept.size + hidden.size < best.drawn) {
      best = { drawn: kept.size + hidden.size, filled: filled.length };
    }
  }
  if (kept.size + hidden.size > limit && filled.length < best.filled) {
    for (const node of order.slice(0, best.filled)) kept.add(node);
    hidden = cutChildren(graph, kept);
  }

  const total = graph.lemmas.size;
  return {
    graph,
    kept,
    hidden,
    total,
    cut: Math.max(0, total - kept.size),
  };
}

function countBlocks(node: Drawn): number {
  let total = 1;
  for (const child of node.into) total += countBlocks(child);
  return total;
}

function summarizeSubtree(node: Drawn): { steps: number; cases: number } {
  if (node.hidden) return { steps: node.hidden.steps, cases: node.hidden.cases };
  if (node.into.length === 0) {
    return { steps: node.steps.length * node.times, cases: node.times };
  }
  let steps = node.steps.length * node.times;
  let cases = 0;
  for (const child of node.into) {
    const sub = summarizeSubtree(child);
    steps += sub.steps * node.times;
    cases += sub.cases * node.times;
  }
  return { steps, cases };
}

function cloneDrawn(node: Drawn): Drawn {
  return {
    ...node,
    steps: [...node.steps],
    inlined: new Map(node.inlined),
    marks: new Set(node.marks),
    restsOnKinds: node.restsOnKinds ? new Set(node.restsOnKinds) : undefined,
    tags: [...node.tags],
    differentGoals: node.differentGoals,
    foldedEntries: node.foldedEntries.map((e) => ({
      ...e,
      steps: [...e.steps],
      inlined: new Map(e.inlined),
    })),
    hidden: node.hidden ? { ...node.hidden } : undefined,
    into: node.into.map(cloneDrawn),
  };
}

type Candidate = {
  parent: Drawn;
  index: number;
  size: number;
  depth: number;
};

const isClean = (node: Drawn): boolean => !hasSubtreeMark(node) && node.errorLabel === undefined;

function collectCandidates(node: Drawn, depth: number, out: Candidate[]): void {
  for (let i = 0; i < node.into.length; i++) {
    const child = node.into[i];
    if (child.hidden !== undefined) continue;
    if (isClean(child)) {
      const size = countBlocks(child);
      if (size > 1) {
        out.push({ parent: node, index: i, size, depth: depth + 1 });
      }
    }
    collectCandidates(child, depth + 1, out);
  }
}

type SiblingRun = {
  parent: Drawn;
  start: number;
  length: number;
  depth: number;
};

function collectRuns(node: Drawn, depth: number, out: SiblingRun[]): void {
  let start = 0;
  for (let i = 0; i <= node.into.length; i++) {
    if (i < node.into.length && isClean(node.into[i])) continue;
    if (i - start > 1) out.push({ parent: node, start, length: i - start, depth: depth + 1 });
    start = i + 1;
  }
  for (const child of node.into) collectRuns(child, depth + 1, out);
}

function summarizeRun(siblings: Drawn[]): Drawn {
  let steps = 0;
  let cases = 0;
  for (const sibling of siblings) {
    const sub = summarizeSubtree(sibling);
    steps += sub.steps;
    cases += sub.cases;
  }
  return {
    ...siblings[0],
    steps: [],
    inlined: new Map(),
    times: 1,
    tags: siblings.flatMap((s) => s.tags),
    differentGoals: false,
    foldedEntries: [],
    into: [],
    hidden: { steps, cases },
  };
}

export function budgetBlocks(input: { roots: RootDrawn[]; limit?: number }): BudgetedBlocks {
  const { limit = PROOF_BLOCKS } = input;
  const roots = input.roots.map(({ root, block }) => ({ root, block: cloneDrawn(block) }));
  const totalBlocks = roots.reduce((sum, r) => sum + countBlocks(r.block), 0);

  let shownBlocks = totalBlocks;
  while (shownBlocks > limit) {
    const candidates: Candidate[] = [];
    for (const r of roots) collectCandidates(r.block, 0, candidates);
    if (candidates.length === 0) {
      const runs: SiblingRun[] = [];
      for (const r of roots) collectRuns(r.block, 0, runs);
      if (runs.length === 0) break;
      runs.sort((a, b) => b.length - a.length || b.depth - a.depth || b.start - a.start);
      const run = runs[0];
      const merged = Math.min(run.length, shownBlocks - limit + 1);
      const from = run.start + run.length - merged;
      for (const [i, child] of run.parent.into.entries()) child.slot ??= i;
      run.parent.into.splice(
        from,
        merged,
        summarizeRun(run.parent.into.slice(from, from + merged)),
      );
      shownBlocks -= merged - 1;
      continue;
    }

    candidates.sort((a, b) => b.size - a.size || b.depth - a.depth || b.index - a.index);
    const pick = candidates[0];
    const target = pick.parent.into[pick.index];
    const summary = summarizeSubtree(target);
    pick.parent.into[pick.index] = {
      ...target,
      steps: [],
      inlined: new Map(),
      into: [],
      hidden: summary,
    };
    shownBlocks -= pick.size - 1;
  }

  return {
    roots,
    totalBlocks,
    shownBlocks,
    hiddenBlocks: Math.max(0, totalBlocks - shownBlocks),
  };
}
