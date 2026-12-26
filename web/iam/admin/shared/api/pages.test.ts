import { expect, it, vi } from 'vitest';

import { iam } from '../../test-support/iam';
import { readAll } from './pages';

vi.mock('./http', async () => ({ http: (await import('../../test-support/iam')).iam }));

it.each([0, 499, 500, 1201])('reads all of %i items, each once', async (count) => {
  const all = Array.from({ length: count }, (_, index) => index);
  iam.answers['/items'] = ({ skip, take }) => all.slice(Number(skip), Number(skip) + Number(take));

  expect(await readAll('/items')).toEqual(all);
});

it('does not return a part when a later page is refused', async () => {
  iam.answers['/items'] = ({ skip }) => {
    if (skip) {
      throw new Error('refused');
    }

    return Array.from({ length: 500 });
  };

  await expect(readAll('/items')).rejects.toThrow('refused');
});
