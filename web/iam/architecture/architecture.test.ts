import { describe, expect, it } from 'vitest';

import { cyclesOf, partsOf, readImports } from './importGraph';
import { partOf, violationsOf } from './rules';

const graph = readImports(`${import.meta.dirname}/..`, ['admin', 'login', 'shared']);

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
