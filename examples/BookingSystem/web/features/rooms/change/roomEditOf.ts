import type { Room } from '../read-model';

export interface RoomDraftValues {
  name?: string;
  capacity?: number;
  version?: string;
}

export interface RoomEdit {
  name: string;
  capacity: number;
  unchanged: boolean;
  /** True when the draft began on another version than the present room. */
  changedSinceSeen: boolean;
  /** Present values that differ from the fields, when comparing. */
  differs: { name?: string; capacity?: number };
  /** Ready-to-send values with the present version, or undefined when the form cannot be sent. */
  send?: { name: string; capacity: number; version: string };
}

/**
 * Pure computation of what the room edit form shows and what "Save changes" would send (architecture.md).
 */
export function roomEditOf(
  draft: RoomDraftValues | undefined,
  present: Room | undefined,
  { rightsKnown = true, compare = false }: { rightsKnown?: boolean; compare?: boolean } = {},
): RoomEdit {
  const name = draft?.name ?? present?.name ?? '';
  const capacity = draft?.capacity ?? present?.capacity ?? 2;
  const trimmed = name.trim();
  const unchanged = present !== undefined && trimmed === present.name && capacity === present.capacity;
  const changedSinceSeen =
    draft?.version !== undefined && present !== undefined && draft.version !== present.version;
  const showDiff = present !== undefined && (compare || changedSinceSeen);
  const differs = showDiff
    ? {
        name: trimmed === present.name ? undefined : present.name,
        capacity: capacity === present.capacity ? undefined : present.capacity,
      }
    : {};
  const canSend = present !== undefined && present.status === 'Active' && rightsKnown && !unchanged;

  return {
    name,
    capacity,
    unchanged,
    changedSinceSeen,
    differs,
    send: canSend ? { name: trimmed, capacity, version: present.version } : undefined,
  };
}
