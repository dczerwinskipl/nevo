import { describe, expect, it } from 'vitest';

import { hotelNoticeOf } from './hotelNotice';

const base = { listed: true, present: 'Theirs', added: false, busy: false };

describe('what the hotel panel says above its buttons', () => {
  it('stays quiet with nothing to review and no failure', () => {
    expect(hotelNoticeOf(base)).toEqual({ kind: 'none', compare: false });
  });

  it('shows the review on a conflict, and keeps comparing on a later failure', () => {
    expect(
      hotelNoticeOf({ ...base, reviewing: 'changed', failure: { action: 'save', kind: 'changed' } }),
    ).toEqual({ kind: 'changed', action: 'save', compare: true });

    expect(
      hotelNoticeOf({ ...base, reviewing: 'changed', failure: { action: 'save', kind: 'failed' } }),
    ).toEqual({ kind: 'failure', failure: { action: 'save', kind: 'failed' }, compare: true });
  });

  it('keeps comparing while a save is under way, without a notice of its own', () => {
    expect(hotelNoticeOf({ ...base, reviewing: 'changed', busy: true })).toEqual({ kind: 'none', compare: true });
  });

  it('places a delete conflict above Delete hotel, and a later save review above Save name', () => {
    expect(
      hotelNoticeOf({ ...base, reviewing: 'changed', failure: { action: 'delete', kind: 'changed' } }),
    ).toEqual({ kind: 'changed', action: 'delete', compare: true });
    expect(hotelNoticeOf({ ...base, reviewing: 'changed' })).toEqual({
      kind: 'changed',
      action: 'save',
      compare: true,
    });
  });

  it('shows named and added reviews when the hotel has a name, and never without one', () => {
    expect(
      hotelNoticeOf({ ...base, reviewing: 'named', failure: { action: 'save', kind: 'named' } }),
    ).toEqual({ kind: 'named', action: 'save', compare: true });
    expect(hotelNoticeOf({ ...base, added: true })).toEqual({ kind: 'added', action: 'save', compare: true });
    expect(hotelNoticeOf({ ...base, present: undefined, reviewing: 'named' })).toEqual({
      kind: 'none',
      compare: false,
    });
  });

  it('treats a deleted hotel as gone even while a review was open', () => {
    expect(hotelNoticeOf({ ...base, listed: false, reviewing: 'changed' })).toEqual({ kind: 'gone' });
    expect(
      hotelNoticeOf({ ...base, reviewing: 'changed', failure: { action: 'save', kind: 'gone' } }),
    ).toEqual({ kind: 'gone' });
  });
});
