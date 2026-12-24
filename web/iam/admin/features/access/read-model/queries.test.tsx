// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

import { startWithExample } from '../../../test-support/example';
import { iam } from '../../../test-support/iam';
import { createSurroundings } from '../../../test-support/render';
import { useHolders } from './queries';

vi.mock('../../../shared/api/http', async (original) => ({
  ...(await original<object>()),
  http: (await import('../../../test-support/iam')).iam,
}));

beforeEach(startWithExample);
afterEach(cleanup);

const open = () => renderHook(useHolders, { wrapper: createSurroundings().Surroundings }).result;

it('has everybody with a role', async () => {
  const result = open();
  await waitFor(() => expect(result.current.pending).toBe(false));

  expect(result.current.error).toBeNull();
  expect(result.current.holders('sales').map(({ user }) => user.name)).toEqual(['anna', 'jan']);
});

it('ends with an error when the access of one user cannot be read, and reads only that again', async () => {
  const answer = iam.answers['/access']!;
  const asked: unknown[] = [];
  let fails = true;
  iam.answers['/access'] = (params) => {
    asked.push(params.id);
    if (fails && params.id === 'jan') {
      throw new Error('The access of jan is not available');
    }

    return answer(params);
  };
  const result = open();
  await waitFor(() => expect(result.current.pending).toBe(false));

  expect(result.current.error?.message).toBe('The access of jan is not available');
  fails = false;
  asked.length = 0;
  await act(async () => void (await result.current.refetch()));

  expect(asked).toEqual(['jan']);
  await waitFor(() => expect(result.current.error).toBeNull());
  expect(result.current.holders('sales')).toHaveLength(2);
});

it('ends with an error when the users cannot be read', async () => {
  iam.answers['/accounts'] = () => {
    throw new Error('No users');
  };
  const result = open();

  await waitFor(() => expect(result.current).toMatchObject({ error: new Error('No users'), pending: false }));
});
