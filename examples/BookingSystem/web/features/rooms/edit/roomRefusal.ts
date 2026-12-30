export const MAX_ROOM_NAME = 100;

export type RoomFieldError = 'empty' | 'long' | 'invalid';

/** `changed`: somebody else changed or deactivated the room at the same moment. */
export type RoomRefusal = RoomFieldError | 'registered' | 'inactive' | 'changed' | 'gone' | 'forbidden' | 'failed';

const BY_CODE: Partial<Record<string, RoomRefusal>> = {
  'room.invalid-name': 'empty',
  'room.name-too-long': 'long',
  'room.invalid-capacity': 'invalid',
  'room.already-registered': 'registered',
  'room.inactive': 'inactive',
  'concurrency-conflict': 'changed',
};

/** Why an action on a room did not happen. A lost answer and a service that is down are `failed`. */
export function refusalOf(error: unknown): RoomRefusal {
  const { status, data } = (error ?? {}) as { status?: number; data?: { nevoCode?: string } };
  const byCode = data?.nevoCode ? BY_CODE[data.nevoCode] : undefined;

  return byCode ?? (status === 404 ? 'gone' : status === 403 ? 'forbidden' : 'failed');
}

/** Which field a refusal belongs to, or `undefined` when it stands above the button. */
export function fieldOf(refusal: RoomRefusal): 'name' | 'capacity' | undefined {
  if (refusal === 'empty' || refusal === 'long') {
    return 'name';
  }
  if (refusal === 'invalid') {
    return 'capacity';
  }

  return undefined;
}

/** Client-side check before sending; returns the first invalid field error, if any. */
export function roomDraftError(name: string, capacity: number): RoomFieldError | undefined {
  const trimmed = name.trim();
  if (!trimmed) {
    return 'empty';
  }
  if (trimmed.length > MAX_ROOM_NAME) {
    return 'long';
  }
  if (!Number.isInteger(capacity) || capacity < 1) {
    return 'invalid';
  }

  return undefined;
}
