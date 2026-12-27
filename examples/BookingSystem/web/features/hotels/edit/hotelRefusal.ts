export type Refusal = 'named' | 'has-rooms' | 'gone' | 'forbidden' | 'failed';

/** Why an action on a hotel did not happen. */
export function refusalOf(error: unknown): Refusal {
  const { status, code } = (error ?? {}) as { status?: number; code?: string };

  return code === 'hotel.already-added'
    ? 'named'
    : code === 'hotel.has-rooms'
      ? 'has-rooms'
      : status === 404
        ? 'gone'
        : status === 403
          ? 'forbidden'
          : 'failed';
}
