import { describe, expect, it } from 'vitest';

import { failureAnswer } from '../../../shared/api/answer';
import { fieldOf, MAX_ROOM_NAME, refusalOf as refusalOfAnswer, roomDraftError } from './roomRefusal';

const refusalOf = (error: unknown) => refusalOfAnswer(failureAnswer(error));

describe('refusalOf and fieldOf', () => {
  it('maps room refusal codes to typed refusals and fields', () => {
    expect(refusalOf({ status: 409, data: { nevoCode: 'room.invalid-name' } })).toBe('empty');
    expect(fieldOf('empty')).toBe('name');

    expect(refusalOf({ status: 409, data: { nevoCode: 'room.name-too-long' } })).toBe('long');
    expect(fieldOf('long')).toBe('name');

    expect(refusalOf({ status: 409, data: { nevoCode: 'room.invalid-capacity' } })).toBe('invalid');
    expect(fieldOf('invalid')).toBe('capacity');

    expect(refusalOf({ status: 409, data: { nevoCode: 'room.already-registered' } })).toBe('registered');
    expect(fieldOf('registered')).toBeUndefined();

    expect(refusalOf({ status: 409, data: { nevoCode: 'room.inactive' } })).toBe('inactive');
    expect(fieldOf('inactive')).toBeUndefined();

    expect(refusalOf({ status: 409, data: { nevoCode: 'concurrency-conflict' } })).toBe('changed');
    expect(fieldOf('changed')).toBeUndefined();
  });

  it('maps HTTP statuses and unknown failures', () => {
    expect(refusalOf({ status: 404 })).toBe('gone');
    expect(refusalOf({ status: 403 })).toBe('forbidden');
    expect(refusalOf({ status: 500 })).toBe('failed');
    expect(refusalOf(new TypeError('Failed to fetch'))).toBe('failed');
  });
});

describe('roomDraftError', () => {
  it('rejects blank names, overly long names, and capacities below 1', () => {
    expect(roomDraftError('   ', 2)).toBe('empty');
    expect(roomDraftError('x'.repeat(MAX_ROOM_NAME + 1), 2)).toBe('long');
    expect(roomDraftError('A 101', 0)).toBe('invalid');
    expect(roomDraftError('A 101', Number.NaN)).toBe('invalid');
    expect(roomDraftError('A 101', 1.5)).toBe('invalid');
  });

  it('accepts valid trimmed names and integer capacities >= 1', () => {
    expect(roomDraftError('  A 101  ', 1)).toBeUndefined();
    expect(roomDraftError('x'.repeat(MAX_ROOM_NAME), 6)).toBeUndefined();
  });
});
