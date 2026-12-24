import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, relative, resolve, sep } from 'node:path';

import ts from 'typescript';

/** Source file → what it imports: another source file by its path from `web/iam`, or a package by its name. */
export type ImportGraph = ReadonlyMap<string, readonly string[]>;

const isSource = (name: string) => /\.tsx?$/.test(name) && !/\.test\.tsx?$/.test(name);

const sourcesIn = (folder: string): string[] =>
  readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name);

    if (entry.isDirectory()) {
      return entry.name === 'test-support' ? [] : sourcesIn(path);
    }

    return isSource(entry.name) ? [path] : [];
  });

const packageOf = (specifier: string) =>
  specifier
    .split('/')
    .slice(0, specifier.startsWith('@') ? 2 : 1)
    .join('/');

function fileOf(importer: string, specifier: string): string {
  const base = resolve(dirname(importer), specifier);
  const file = [`${base}.ts`, `${base}.tsx`, join(base, 'index.ts'), base].find(
    (path) => existsSync(path) && statSync(path).isFile(),
  );
  if (!file) {
    throw new Error(`${importer} imports ${specifier}, which is not there.`);
  }

  return file;
}

/**
 * The imports of the production code in `folders`. The compiler's own reader finds them, `import type`
 * and `import()` included: a dependency on a type is a dependency too.
 */
export function readImports(root: string, folders: readonly string[]): ImportGraph {
  const name = (path: string) => relative(root, path).split(sep).join('/');

  return new Map(
    folders
      .flatMap((folder) => sourcesIn(join(root, folder)))
      .map((path) => {
        const { importedFiles } = ts.preProcessFile(readFileSync(path, 'utf8'), true, true);
        const imports = importedFiles.map(({ fileName }) =>
          fileName.startsWith('.') ? name(fileOf(path, fileName)) : packageOf(fileName),
        );

        return [name(path), [...new Set(imports)]];
      }),
  );
}

/** The same graph with files put together into the parts that `partOf` names. */
export function partsOf(
  graph: ImportGraph,
  partOf: (file: string) => string | undefined,
): Map<string, string[]> {
  const parts = new Map<string, Set<string>>();
  for (const [file, imports] of graph) {
    const from = partOf(file);
    if (from === undefined) {
      continue;
    }
    const targets = parts.get(from) ?? new Set();
    parts.set(from, targets);
    for (const to of imports.map(partOf)) {
      if (to !== undefined && to !== from) {
        targets.add(to);
      }
    }
  }

  return new Map([...parts].map(([part, targets]) => [part, [...targets].sort()]));
}

/** What reaches itself again, one list for each group that does (Tarjan's strongly connected components). */
export function cyclesOf(graph: ImportGraph): string[][] {
  const order = new Map<string, number>();
  const lowest = new Map<string, number>();
  const open: string[] = [];
  const cycles: string[][] = [];

  const visit = (node: string) => {
    order.set(node, order.size);
    lowest.set(node, order.get(node)!);
    open.push(node);
    for (const next of graph.get(node) ?? []) {
      if (!order.has(next)) {
        visit(next);
      }
      if (open.includes(next)) {
        lowest.set(node, Math.min(lowest.get(node)!, lowest.get(next)!));
      }
    }
    if (lowest.get(node) === order.get(node)) {
      const group = open.splice(open.indexOf(node));
      if (group.length > 1) {
        cycles.push(group.sort());
      }
    }
  };
  for (const node of graph.keys()) {
    if (!order.has(node)) {
      visit(node);
    }
  }

  return cycles;
}
