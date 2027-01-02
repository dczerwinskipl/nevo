import { describe, expect, it, vi } from 'vitest';

import { doneAnswer, failureAnswer } from './answer';

/** As the HTTP client throws it. */
const failure = (status: number, nevoCode?: string) => ({ status, data: nevoCode ? { nevoCode } : {} });

describe('the reader of an answer', () => {
  it('reads the version of what was written, and none after a deletion', () => {
    expect(doneAnswer({ version: 'v' })).toEqual({ kind: 'done', version: 'v' });
    expect(doneAnswer({})).toEqual({ kind: 'done', version: null });
    expect(doneAnswer(undefined)).toEqual({ kind: 'done', version: null });
  });

  it.each([
    [failure(409, 'concurrency-conflict'), { kind: 'conflict' }],
    [failure(409, 'room.already-registered'), { kind: 'refused', code: 'room.already-registered' }],
    [failure(409, 'operation.expired'), { kind: 'too-old' }],
    [failure(409, 'operation.try-again'), { kind: 'unknown' }],
    [failure(403), { kind: 'forbidden' }],
    [failure(404), { kind: 'gone' }],
    [failure(503, 'operation.try-again'), { kind: 'unknown' }],
    [failure(500), { kind: 'unknown' }],
    [failure(409), { kind: 'unknown' }],
    [failure(0), { kind: 'unknown' }],
    [new TypeError('Failed to fetch'), { kind: 'unknown' }],
  ])('reads %o', (error, answer) => {
    expect(failureAnswer(error)).toEqual(answer);
  });

  it.each([failure(400), failure(409, 'operation.reused')])('says %o, an error of our own, to the console', (error) => {
    const said = vi.spyOn(console, 'error').mockImplementation(() => {});

    expect(failureAnswer(error)).toEqual({ kind: 'unknown' });
    expect(said).toHaveBeenCalled();
    said.mockRestore();
  });

  it('throws an ended sign-in on: it is no answer about the operation', () => {
    expect(() => failureAnswer(failure(401))).toThrow();
  });
});
