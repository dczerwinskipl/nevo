import type { Answer } from '../../shared/api/answer';

export const MAX_ROOM_NAME = 100;

export type RoomFieldError = 'empty' | 'long' | 'invalid';

/** `changed`: somebody else changed or deactivated the room at the same moment. */
export type RoomRefusal = RoomFieldError | 'registered' | 'inactive' | 'changed' | 'gone' | 'forbidden' | 'failed';

export interface RoomActionFailure {
  action: 'save' | 'take';
  kind: RoomRefusal | 'unread';
}

const BY_CODE: Partial<Record<string, RoomRefusal>> = {
  'room.invalid-name': 'empty',
  'room.name-too-long': 'long',
  'room.invalid-capacity': 'invalid',
  'room.already-registered': 'registered',
  'room.inactive': 'inactive',
};

/** Why an action on a room did not happen. A lost answer and a service that is down are `failed`. */
export function refusalOf(answer: Answer): RoomRefusal | 'done' {
  switch (answer.kind) {
    case 'done':
    case 'gone':
    case 'forbidden':
      return answer.kind;
    case 'conflict':
      return 'changed';
    case 'refused':
      return BY_CODE[answer.code] ?? 'failed';
    default:
      return 'failed';
  }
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
