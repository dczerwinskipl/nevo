import { describe, expect, it } from 'vitest';

import { isTaken, nameError } from './nameRules';

describe('nameError', () => {
  it('refuses an empty name', () => {
    expect(nameError('')).toBe('empty');
  });

  it('accepts up to 100 characters and refuses 101', () => {
    expect(nameError('a'.repeat(100))).toBeUndefined();
    expect(nameError('a'.repeat(101))).toBe('long');
  });
});

describe('isTaken', () => {
  const hotels = [
    { hotelId: '1', name: 'Grand' },
    { hotelId: '2', name: 'Harbour' },
    { hotelId: '3' },
  ];

  it('is true when another hotel has the same name', () => {
    expect(isTaken('Grand', hotels, '2')).toBe(true);
    expect(isTaken('Grand', hotels)).toBe(true);
  });

  it('is false for the hotel itself or an unused name', () => {
    expect(isTaken('Grand', hotels, '1')).toBe(false);
    expect(isTaken('Central', hotels, '1')).toBe(false);
  });
});
