import { describe, expect, it } from 'vitest';

import { roomNoticeOf } from './roomNotice';

const usual = { status: 'Active' as const, takenHere: false, reviewing: false, added: false, busy: false };
const failed = { action: 'save', kind: 'failed' } as const;

describe('what the panel of a room says', () => {
  it('says nothing about a room as the user has seen it', () => {
    expect(roomNoticeOf(usual)).toEqual({ kind: 'none', compare: false });
  });

  it('says that somebody else took it out of use, also without a refusal', () => {
    expect(roomNoticeOf({ ...usual, status: 'Inactive' })).toEqual({ kind: 'inactive', compare: true });
    expect(roomNoticeOf({ ...usual, failure: { action: 'take', kind: 'inactive' } })).toEqual({
      kind: 'inactive',
      compare: true,
    });
    expect(roomNoticeOf({ ...usual, status: 'Inactive', takenHere: true })).toEqual({ kind: 'none', compare: false });
  });

  it('says that somebody changed it, above the refused button', () => {
    const failure = { action: 'take', kind: 'changed' } as const;

    expect(roomNoticeOf({ ...usual, failure, reviewing: true })).toEqual({
      kind: 'changed',
      action: 'take',
      compare: true,
    });
  });

  it('keeps comparing after a later failure', () => {
    for (const before of [{ reviewing: true }, { added: true }]) {
      expect(roomNoticeOf({ ...usual, ...before, failure: failed })).toEqual({
        kind: 'failure',
        failure: failed,
        compare: true,
      });
    }
  });

  it('compares nothing with a room that is not there', () => {
    const failure = { action: 'save', kind: 'gone' } as const;

    expect(roomNoticeOf({ ...usual, failure, reviewing: true })).toEqual({ kind: 'failure', failure, compare: false });
  });

  it('says that it was added already, and nothing while an action is under way', () => {
    expect(roomNoticeOf({ ...usual, added: true })).toEqual({ kind: 'added', action: 'save', compare: true });
    expect(roomNoticeOf({ ...usual, added: true, busy: true })).toEqual({ kind: 'none', compare: true });
  });
});
