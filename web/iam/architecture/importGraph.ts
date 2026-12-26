import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, relative, resolve, sep } from 'node:path';

import ts from 'typescript';

/** Source file → what it imports: another source file by its path from `web/iam`, or a package by its name. */
export type ImportGraph = ReadonlyMap<string, readonly string[]>;

const isSource = (name: string) => /\.[cm]?[jt]sx?$/.test(name) && !/\.test\.tsx?$/.test(name);

const sourcesIn = (folder: string): string[] =>
  readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name);

    if (entry.isDirectory()) {
      return entry.name === 'test-support' || skipped.includes(entry.name) ? [] : sourcesIn(path);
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

/** An address that is known only when the code runs. No package has this name, so the rules refuse it. */
const UNKNOWN = '(computed)';

/** What a file imports: `import`, `export … from`, types and `import()` included. */
export function specifiersOf(name: string, text: string): string[] {
  const found: string[] = [];
  const add = (node: ts.Node | undefined) =>
    found.push(node && ts.isStringLiteralLike(node) ? node.text : UNKNOWN);
  const visit = (node: ts.Node): void => {
    if (ts.isImportDeclaration(node) || (ts.isExportDeclaration(node) && node.moduleSpecifier)) {
      add(node.moduleSpecifier);
    } else if (ts.isExternalModuleReference(node)) {
      add(node.expression);
    } else if (ts.isImportTypeNode(node)) {
      add(ts.isLiteralTypeNode(node.argument) ? node.argument.literal : undefined);
    } else if (ts.isCallExpression(node)) {
      if (node.expression.kind === ts.SyntaxKind.ImportKeyword) {
        add(node.arguments[0]);
      } else if (node.expression.getText().startsWith('import.meta.glob')) {
        add(undefined);
      }
    }
    ts.forEachChild(node, visit);
  };
  visit(ts.createSourceFile(name, text, ts.ScriptTarget.Latest, true));

  return found;
}

/** Not written here, or not a part of either application. */
const skipped = ['.live', 'dist', 'node_modules', 'vendor'];

/** The imports of all production code below `root`, wherever it is: a folder the rules do not know is a mistake as well. */
export function readImports(root: string): ImportGraph {
  const name = (path: string) => relative(root, path).split(sep).join('/');

  return new Map(
    sourcesIn(root).map((path) => {
      const imports = specifiersOf(path, readFileSync(path, 'utf8')).map((specifier) =>
        specifier.startsWith('.') ? name(fileOf(path, specifier)) : packageOf(specifier),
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
