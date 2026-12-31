import { describe, expect, it } from 'vitest';

import { hotelNoticeOf } from './hotelNotice';

const usual = { listed: true, present: 'Baltic', added: false, busy: false };
const failed = { action: 'save', kind: 'failed' } as const;
const changed = { action: 'delete', kind: 'changed' } as const;

describe('what the panel of a hotel says', () => {
  it('says nothing about a hotel as the user has seen it', () => {
    expect(hotelNoticeOf(usual)).toEqual({ kind: 'none', compare: false });
  });

  it('says that the hotel is gone, whatever was compared before', () => {
    expect(hotelNoticeOf({ ...usual, listed: false, reviewing: 'changed' })).toEqual({ kind: 'gone' });
    expect(hotelNoticeOf({ ...usual, failure: { action: 'save', kind: 'gone' } })).toEqual({ kind: 'gone' });
  });

  it('says that somebody changed it, above the refused button', () => {
    expect(hotelNoticeOf({ ...usual, failure: changed, reviewing: 'changed' })).toEqual({
      kind: 'changed',
      action: 'delete',
      compare: true,
    });
  });

  it('keeps comparing after a later failure', () => {
    for (const before of [{ reviewing: 'changed' as const }, { added: true }]) {
      expect(hotelNoticeOf({ ...usual, ...before, failure: failed })).toEqual({
        kind: 'failure',
        failure: failed,
        compare: true,
      });
    }
  });

  it('says that it was added already, and nothing while an action is under way', () => {
    expect(hotelNoticeOf({ ...usual, added: true })).toEqual({ kind: 'added', action: 'save', compare: true });
    expect(hotelNoticeOf({ ...usual, added: true, busy: true })).toEqual({ kind: 'none', compare: true });
  });

  it('compares nothing with a hotel without a name', () => {
    const failure = { action: 'save', kind: 'named' } as const;

    expect(hotelNoticeOf({ ...usual, present: undefined, failure, reviewing: 'named' })).toEqual({
      kind: 'failure',
      failure,
      compare: false,
    });
  });
});
