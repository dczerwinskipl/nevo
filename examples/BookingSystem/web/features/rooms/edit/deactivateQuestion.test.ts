import i18next from 'i18next';
import { describe, expect, it } from 'vitest';

import type { Reservation } from '../../reservations/read-model';
import { roomsMessages } from '../messages';
import { deactivateQuestion, unconfirmedCount } from './deactivateQuestion';

const stay = (id: string, status: 'Confirmed' | 'Pending'): Reservation => ({
  version: '12345678901234567890123456789012',
  reservationId: id,
  hotelId: 'h1',
  roomId: 'r1',
  roomName: 'A 101',
  start: '2026-12-28',
  end: '2026-12-30',
  status,
  confirmBy: status === 'Pending' ? '2026-12-28T12:00:00Z' : null,
  proposal: null,
});

function translator(lng: 'en' | 'pl') {
  const instance = i18next.createInstance();
  void instance.init({ lng, resources: { en: { translation: roomsMessages.en }, pl: { translation: roomsMessages.pl } } });
  return instance.t.bind(instance);
}

describe('deactivateQuestion', () => {
  const en = translator('en');
  const pl = translator('pl');

  it('warns without reservation sentences when the room has no stays', () => {
    expect(deactivateQuestion([], en)).toBe('It can no longer be reserved. The room cannot be put back into use.');
  });

  it('says reservations are unknown when they could not be read', () => {
    expect(deactivateQuestion(undefined, en)).toBe(
      'It can no longer be reserved. The room cannot be put back into use. It is not known whether the room has reservations. Confirmed ones stay valid.',
    );
  });

  it('says confirmed stays remain valid when all stays are confirmed', () => {
    expect(deactivateQuestion([stay('1', 'Confirmed')], en)).toBe(
      'It can no longer be reserved. The room cannot be put back into use. Confirmed reservations stay valid.',
    );
  });

  it('counts unconfirmed stays and explains what happens after the deadline', () => {
    const rows = [stay('1', 'Confirmed'), stay('2', 'Pending')];
    expect(unconfirmedCount(rows)).toBe(1);
    expect(deactivateQuestion(rows, en)).toBe(
      'It can no longer be reserved. The room cannot be put back into use. Confirmed reservations stay valid. 1 reservation is not confirmed. It can be confirmed only while their time runs. After that, the room cannot be reserved again.'.replace(
        'their time',
        'its time',
      ),
    );
  });

  it('uses plural forms in English and Polish', () => {
    const three = [stay('1', 'Pending'), stay('2', 'Pending'), stay('3', 'Pending')];
    expect(deactivateQuestion(three, en)).toContain('3 reservations are not confirmed.');
    expect(deactivateQuestion(three, pl)).toContain('3 rezerwacje nie są potwierdzone.');

    const five = [...three, stay('4', 'Pending'), stay('5', 'Pending')];
    expect(deactivateQuestion(five, pl)).toContain('5 rezerwacji nie jest potwierdzonych.');
  });
});
