import { describe, expect, it } from 'vitest';

import type { Room } from '../read-model';
import { roomRows } from './roomRows';

const room = (roomId: string, name: string, status: 'Active' | 'Inactive' = 'Active'): Room => ({
  roomId,
  hotelId: 'h1',
  name,
  capacity: 2,
  status,
  version: `v-${roomId}`,
});

describe('roomRows', () => {
  const sample: Room[] = [
    room('1', 'A 1000'),
    room('2', 'A 102'),
    room('3', 'A 101'),
    room('4', 'Domek w ogrodzie'),
    room('5', 'A 10', 'Inactive'),
    room('6', 'A 2', 'Inactive'),
  ];

  it('orders active rooms in natural numeric order', () => {
    expect(roomRows(sample, 'active', '').map((r) => r.name)).toEqual([
      'A 101',
      'A 102',
      'A 1000',
      'Domek w ogrodzie',
    ]);
  });

  it('orders inactive rooms in natural numeric order', () => {
    expect(roomRows(sample, 'inactive', '').map((r) => r.name)).toEqual(['A 2', 'A 10']);
  });

  it('filters by trimmed case-insensitive substring', () => {
    expect(roomRows(sample, 'active', '  a 10 ').map((r) => r.name)).toEqual(['A 101', 'A 102', 'A 1000']);
    expect(roomRows(sample, 'active', 'DOMEK').map((r) => r.name)).toEqual(['Domek w ogrodzie']);
    expect(roomRows(sample, 'active', 'XYZ')).toEqual([]);
  });
});
