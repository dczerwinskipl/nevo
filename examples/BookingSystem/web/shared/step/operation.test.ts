import { beforeEach, describe, expect, it, vi } from 'vitest';

import { signIn } from '../session';
import { runOperation, type Operation } from './operation';
import { startSteps, stepStore } from './steps';

vi.mock('../session', () => ({ signIn: vi.fn() }));

interface Contents {
  name: string;
  version: string;
  newId: string;
}

const STEP = 'room:1/room';
const lost = () => Promise.reject(new TypeError('Failed to fetch'));
let sent: (Contents & { operationId: string })[];
let reply: () => Promise<unknown>;
const operation: Operation<Contents> = {
  name: 'room.save',
  send: (command) => {
    sent.push(command);
    return reply();
  },
  made: ['newId'],
};
const run = (contents: Partial<Contents> = {}) =>
  runOperation(STEP, operation, { name: 'Oak', version: 'v1', newId: 'n1', ...contents });

beforeEach(() => {
  sent = [];
  reply = lost;
  startSteps(undefined);
});

describe('sending an operation of a step', () => {
  it('keeps it before it is sent, and one at a time', async () => {
    reply = () => {
      expect(stepStore().unfinished(STEP)).toMatchObject({ operation: 'room.save', id: sent[0]!.operationId });

      return new Promise(() => {});
    };

    void run();

    expect(await run()).toBeUndefined();
    expect(sent).toHaveLength(1);
  });

  it('repeats the same contents with the same identity, the old version and what was made for the press (N2)', async () => {
    await run();

    const again = await run({ version: 'v2', newId: 'n2' });

    expect(sent[1]).toEqual(sent[0]);
    expect(again!.contents).toEqual({ name: 'Oak', version: 'v1', newId: 'n1' });
  });

  it('makes another one for other contents', async () => {
    await run();

    await run({ name: 'Pine', version: 'v2' });

    expect(sent[1]).toMatchObject({ name: 'Pine', version: 'v2' });
    expect(sent[1]!.operationId).not.toBe(sent[0]!.operationId);
  });

  it.each([
    ['done', () => Promise.resolve({ version: 'v2' })],
    ['refused', () => Promise.reject({ status: 409, data: { nevoCode: 'room.inactive' } })],
    ['in conflict', () => Promise.reject({ status: 409, data: { nevoCode: 'concurrency-conflict' } })],
    ['not allowed', () => Promise.reject({ status: 403 })],
  ])('forgets it once it is %s', async (_, answer) => {
    reply = answer;

    await run();

    expect(stepStore().unfinished(STEP)).toBeUndefined();
  });

  it('stays unfinished when the sign-in has ended, and signs in', async () => {
    reply = () => Promise.reject({ status: 401 });

    expect((await run())!.answer).toEqual({ kind: 'unknown' });
    expect(signIn).toHaveBeenCalled();
    expect(stepStore().unfinished(STEP)).toBeDefined();
  });
});
