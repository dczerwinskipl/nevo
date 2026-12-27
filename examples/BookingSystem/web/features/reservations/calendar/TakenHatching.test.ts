import { parseDate } from '@internationalized/date';
import { expect, it } from 'vitest';

import { hatchRuns } from './TakenHatching';

const monday = parseDate('2026-03-02');
const runs = (...days: string[]) => hatchRuns(new Set(days), monday, 5);

it('draws neighbouring nights of a week as one, and a run over a week in two parts', () => {
  expect(runs('2026-03-07', '2026-03-08', '2026-03-09', '2026-03-10', '2026-03-12')).toEqual([
    { row: 0, column: 5, length: 2 },
    { row: 1, column: 0, length: 2 },
    { row: 1, column: 3, length: 1 },
  ]);
});

it('leaves out the nights of weeks that are not shown', () => {
  expect(runs('2026-03-01', '2026-04-06', '2026-04-05')).toEqual([{ row: 4, column: 6, length: 1 }]);
});
