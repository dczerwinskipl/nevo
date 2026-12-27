import { readFileSync } from 'node:fs';

import { describe, expect, it } from 'vitest';

import { cyclesOf, partsOf, readImports, specifiersOf } from './importGraph';
import { partOf, violationsOf, writes } from './rules';

const root = `${import.meta.dirname}/..`;
const graph = readImports(root);

describe('the code of the front end', () => {
  it('has every source file in the graph', () => {
    expect(graph.size).toBeGreaterThan(30);
    expect(graph.get('app/router.tsx')).toContain('features/rooms/list/RoomsPage.tsx');
    expect(graph.get('features/hotels/read-model/api.ts')).toContain('made-up.ts');
  });

  it('depends only in the allowed directions', () => {
    expect(violationsOf(graph)).toEqual([]);
  });

  it('only reads in its read models', () => {
    const files = [...graph.keys()].filter((file) => partOf(file)?.endsWith('/read-model'));

    expect(files.length).toBeGreaterThan(5);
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
    ['a screen in a read model', 'features/rooms/read-model/api.ts', 'features/rooms/list/RoomsPage.tsx'],
    ['translations in a read model', 'features/rooms/read-model/api.ts', 'react-i18next'],
    ['made-up data in a component', 'features/rooms/list/RoomsPage.tsx', 'made-up.ts'],
    ['made-up data in the frame', 'app/AppLayout.tsx', 'made-up.ts'],
    ['a feature in made-up data', 'made-up.ts', 'features/rooms/read-model/api.ts'],
    ['the application in made-up data', 'made-up.ts', 'app/api.ts'],
    ['a new direction', 'features/reservations/list/ReservationsPage.tsx', 'features/rooms/index.ts'],
    ['the inside of a read model', 'features/reservations/list/ReservationsPage.tsx', 'features/rooms/read-model/api.ts'],
    ['the application', 'features/rooms/list/RoomsPage.tsx', 'app/router.tsx'],
    ['a request from a screen', 'features/rooms/list/RoomsPage.tsx', 'shared/api/http.ts'],
    ['a feature in shared code', 'shared/page/Page.tsx', 'features/hotels/read-model/index.ts'],
    ['the inside of a feature in the application', 'app/AppLayout.tsx', 'features/hotels/list/HotelsPage.tsx'],
    ['a client of its own', 'features/rooms/read-model/api.ts', '@nevo/http-client'],
    ['a tool in the application', 'shared/hotel.ts', 'vite'],
    ['what is made for tests', 'shared/hotel.ts', 'test-support/application.ts'],
    ['a folder next to the features', 'shared/hotel.ts', 'widgets/x.ts'],
  ])('refuse %s', (_, file, target) => {
    expect(importing(file, target)).toHaveLength(1);
  });

  it.each([
    ['a read model in a screen', 'features/reservations/list/ReservationsPage.tsx', 'features/rooms/read-model/index.ts'],
    ['a page in the router', 'app/router.tsx', 'features/rooms/list/RoomsPage.tsx'],
    ['made-up data in a read model', 'features/rooms/read-model/api.ts', 'made-up.ts'],
    ['the shapes of the contracts in made-up data', 'made-up.ts', 'features/rooms/read-model/types.ts'],
  ])('allow %s', (_, file, target) => {
    expect(importing(file, target)).toEqual([]);
  });

  it.each(['widgets/x.ts', 'x.ts', 'features/common.ts', 'shared.ts'])('refuse code in %s', (file) => {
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
