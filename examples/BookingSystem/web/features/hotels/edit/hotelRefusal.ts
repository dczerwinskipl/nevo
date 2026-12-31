/** `changed`: somebody else renamed or deleted the hotel at the same moment. */
export type Refusal = 'named' | 'has-rooms' | 'empty' | 'long' | 'changed' | 'gone' | 'forbidden' | 'failed';

/** An action on a hotel that did not happen, or whose result could not be read. */
export interface Failure {
  /** The button the message stands above. */
  action: string;
  kind: Refusal | 'unread';
}

const BY_CODE: Partial<Record<string, Refusal>> = {
  'hotel.already-added': 'named',
  'hotel.has-rooms': 'has-rooms',
  'hotel.invalid-name': 'empty',
  'hotel.name-too-long': 'long',
  'concurrency-conflict': 'changed',
};

/** Why an action on a hotel did not happen. A lost answer and a service that is down are `failed`. */
export function refusalOf(error: unknown): Refusal {
  // As the HTTP client has it: the status of the answer, and the code in its problem document.
  const { status, data } = (error ?? {}) as { status?: number; data?: { nevoCode?: string } };
  const byCode = data?.nevoCode ? BY_CODE[data.nevoCode] : undefined;

  return byCode ?? (status === 404 ? 'gone' : status === 403 ? 'forbidden' : 'failed');
}
