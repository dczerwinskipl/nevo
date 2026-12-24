import { readFileSync } from 'node:fs';

import { describe, expect, it } from 'vitest';

import { cyclesOf, partsOf, readImports, specifiersOf } from './importGraph';
import { partOf, violationsOf, writes } from './rules';

const root = `${import.meta.dirname}/..`;
const graph = readImports(root);

describe('the code of web/iam', () => {
  it('has every source file in the graph', () => {
    expect(graph.size).toBeGreaterThan(100);
    expect(graph.get('admin/features/roles/page/RolePage.tsx')).toContain(
      'admin/features/roles/read-model/index.ts',
    );
  });

  it('depends only in the allowed directions', () => {
    expect(violationsOf(graph)).toEqual([]);
  });

  it('only reads in its read models', () => {
    const files = [...graph.keys()].filter((file) => partOf(file)?.endsWith('/read-model'));

    expect(files.length).toBeGreaterThan(10);
    expect(files.filter((file) => writes(readFileSync(`${root}/${file}`, 'utf8')))).toEqual([]);
  });

  it('has no cycle of files', () => {
    expect(cyclesOf(graph)).toEqual([]);
  });

  it('has no cycle of features and read models', () => {
    expect(cyclesOf(partsOf(graph, partOf))).toEqual([]);
  });
});

describe('the rules', () => {
  const importing = (file: string, target: string) => violationsOf(new Map([[file, [target]]]));

  it.each([
    [
      'a dialog in a read model',
      'admin/features/roles/read-model/queries.ts',
      'admin/features/roles/index.ts',
    ],
    ['a component library in a read model', 'admin/features/roles/read-model/queries.ts', '@nevo/ui'],
    ['translations in a read model', 'admin/features/roles/read-model/queries.ts', 'react-i18next'],
    ['formatting in a read model', 'admin/features/roles/read-model/queries.ts', 'admin/shared/format.ts'],
    [
      'its own write in a read model',
      'admin/features/roles/read-model/queries.ts',
      'admin/features/roles/api.ts',
    ],
    [
      'a read model that turns the direction',
      'admin/features/users/read-model/queries.ts',
      'admin/features/access/read-model/index.ts',
    ],
    ['the inside of a feature', 'admin/features/users/page/UserPage.tsx', 'admin/features/access/given.ts'],
    [
      'the inside of a read model',
      'admin/features/users/page/UserPage.tsx',
      'admin/features/access/read-model/held.ts',
    ],
    [
      'the inside of its own read model',
      'admin/features/access/given.ts',
      'admin/features/access/read-model/held.ts',
    ],
    ['a new direction', 'admin/features/access/user/AccessTab.tsx', 'admin/features/users/index.ts'],
    ['the application', 'admin/features/users/page/UserPage.tsx', 'admin/app/router.tsx'],
    ['a request from a screen', 'admin/features/users/page/UserPage.tsx', 'admin/shared/api/http.ts'],
    ['a feature in shared code', 'admin/shared/format.ts', 'admin/features/roles/read-model/index.ts'],
    ['a feature in made-up data', 'admin/made-up.ts', 'admin/features/roles/read-model/index.ts'],
    [
      'the inside of a feature in the application',
      'admin/app/AdminLayout.tsx',
      'admin/features/users/status.ts',
    ],
    ['a test helper', 'admin/shared/format.ts', 'admin/test-support/iam.ts'],
    ['a test', 'admin/shared/format.ts', 'admin/shared/freeId.test.ts'],
    ['a folder next to the features', 'admin/features/access/given.ts', 'widgets/x.ts'],
    ['a client of its own', 'admin/features/users/api.ts', '@nevo/http-client'],
    ['an alias', 'login/LoginApp.tsx', '@/features'],
    ['a tool in the application', 'admin/shared/format.ts', 'vite'],
    ['the application in made-up data', 'admin/made-up.ts', 'admin/app/start.ts'],
    ['the console in the login pages', 'login/LoginApp.tsx', 'admin/shared/format.ts'],
    ['the console in what both use', 'shared/i18n.ts', 'admin/shared/format.ts'],
  ])('refuse %s', (_, file, target) => {
    expect(importing(file, target)).toHaveLength(1);
  });

  it('refuse a component in a read model', () => {
    expect(violationsOf(new Map([['admin/features/roles/read-model/Role.tsx', []]]))).toHaveLength(1);
  });

  it.each([
    [
      'a read model in a screen',
      'admin/features/events/useNames.ts',
      'admin/features/users/read-model/index.ts',
    ],
    ['the entry of a feature', 'admin/features/users/page/UserPage.tsx', 'admin/features/access/index.ts'],
    ['a page in the router', 'admin/app/router.tsx', 'admin/features/users/page/UserPage.tsx'],
    ['a request from an api', 'admin/features/users/api.ts', 'admin/shared/api/http.ts'],
    ['what both sites use', 'login/LoginApp.tsx', 'shared/i18n.ts'],
  ])('allow %s', (_, file, target) => {
    expect(importing(file, target)).toEqual([]);
  });

  it.each([
    'admin/widgets/x.ts',
    'admin/x.ts',
    'admin/features/common.ts',
    'common/x.ts',
    'x.ts',
    'shared.ts',
  ])('refuse code in %s', (file) => {
    expect(violationsOf(new Map([[file, []]]))).toHaveLength(1);
  });

  it('see every way to import', () => {
    const code = `
      import a from './a';
      import type { B } from './b';
      import './c.css';
      export * from './d';
      export * as e from './e';
      export type { F } from './f';
      type G = import('./g').G;
      const h = <p>don't \`stop</p>; const i = import('./i');
      const j = import(name);
      const k = import.meta.glob('./k/*.ts');
    `;

    expect(specifiersOf('x.tsx', code)).toEqual([
      ...['./a', './b', './c.css', './d', './e', './f', './g', './i'],
      ...['(computed)', '(computed)'],
    ]);
  });

  it('see a write in a read model', () => {
    expect(writes("http.get<Role[]>('/roles')")).toBe(false);
    expect(writes("http.post('/roles', role)")).toBe(true);
    expect(writes('useMutation({ mutationFn })')).toBe(true);
  });

  it('find a cycle', () => {
    const cycle = new Map([
      ['a', ['b']],
      ['b', ['c', 'd']],
      ['c', ['a']],
      ['d', []],
    ]);

    expect(cyclesOf(cycle)).toEqual([['a', 'b', 'c']]);
  });
});
