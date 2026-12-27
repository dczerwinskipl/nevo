import { describe, expect, it } from 'vitest';

import { roomFreeOf, type RoomAnswer } from './roomFree';

const ENDED = 10_000;
const answer = (changes: Partial<RoomAnswer> = {}) =>
  roomFreeOf({
    refused: false,
    mayCheck: true,
    failed: false,
    outOfUse: false,
    listed: false,
    readAt: ENDED + 60_000,
    holdEndedAt: ENDED,
    ...changes,
  });

describe('whether the room is still free', () => {
  it.each([
    ['it is among the free rooms', { listed: true }, 'yes'],
    ['it is not among them', {}, 'no'],
    ['they are not read yet', { listed: undefined, readAt: 0 }, 'checking'],
    ['they could not be read', { failed: true }, 'unknown'],
    ['the user may not read them', { mayCheck: false, listed: undefined }, 'unknown'],
    ['the room is out of use', { outOfUse: true, readAt: ENDED }, 'no'],
    ['a new reservation was just refused', { refused: true, listed: true }, 'no'],
  ] as const)('is as expected when %s', (_, changes, free) => {
    expect(answer(changes)).toBe(free);
  });

  it('does not believe "taken" of an answer from when the hold was just ending', () => {
    expect(answer({ readAt: ENDED })).toBe('checking');
    expect(answer({ readAt: ENDED + 1_499 })).toBe('checking');
    expect(answer({ readAt: ENDED + 1_500 })).toBe('no');
  });

  it('believes "free" at once', () => {
    expect(answer({ readAt: ENDED, listed: true })).toBe('yes');
  });
});
