import type { Answer } from '../../shared/api/answer';

/** `changed`: somebody else renamed or deleted the hotel at the same moment. */
export type Refusal = 'named' | 'has-rooms' | 'empty' | 'long' | 'changed' | 'gone' | 'forbidden' | 'failed';

/** An action on a hotel that did not happen, or whose result could not be read. */
export interface Failure {
  /** The button the message stands above. */
  action: 'add' | 'save' | 'delete';
  kind: Refusal | 'unread';
}

const BY_CODE: Partial<Record<string, Refusal>> = {
  'hotel.already-added': 'named',
  'hotel.has-rooms': 'has-rooms',
  'hotel.invalid-name': 'empty',
  'hotel.name-too-long': 'long',
};

/** Why an action on a hotel did not happen. A lost answer and a service that is down are `failed`. */
export function refusalOf(answer: Answer): Refusal | 'done' {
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
