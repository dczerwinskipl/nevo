import { useRef, useState } from 'react';

import type { Answer } from '../../shared/api/answer';
import { useHotel } from '../../shared/hotel';
import { isRecord } from '../../shared/step/steps';
import { useStepDraft } from '../../shared/step/useStepDraft';
import { useRooms, type Room } from './read-model';
import { fieldOf, roomDraftError, type RoomFieldError } from './roomRefusal';

/** What a tab keeps of the room form: only what the user typed, and what it belongs to. */
export interface KeptRoom {
  name?: string;
  capacity?: number;
  /** The version the user had seen when they began; none for a new room. */
  version?: string;
  /** The id chosen for a new room. */
  id?: string;
  hotelId?: string;
}

export function keptRoomOf(kept: unknown): KeptRoom | undefined {
  if (!isRecord(kept)) {
    return undefined;
  }
  const text = (value: unknown) => (typeof value === 'string' ? value : undefined);
  const { name, capacity, version, id, hotelId } = kept;

  return {
    name: text(name),
    capacity: typeof capacity === 'number' ? capacity : undefined,
    version: text(version),
    id: text(id),
    hotelId: text(hotelId),
  };
}

/**
 * What is typed into the room form. Owned by the step store so a done operation settles the draft even after a layout
 * rebuild (F1). `clear` goes back to the present values.
 */
export function useRoomDraft(room?: Room) {
  const { hotelId } = useHotel();
  const rooms = useRooms(hotelId);
  const [kept, keep] = useStepDraft(keptRoomOf);
  const [fallbackId, setFallbackId] = useState(() => room?.roomId ?? crypto.randomUUID());
  const roomId = room?.roomId ?? kept?.id ?? fallbackId;
  const nameDraft = kept?.name;
  const capacityDraft = kept?.capacity;
  const seen = kept?.version;

  const write = (next: { name?: string; capacity?: number }, nextId = roomId) => {
    const version = seen ?? room?.version;
    keep(
      next.name === undefined && next.capacity === undefined
        ? undefined
        : { ...next, version, id: room ? undefined : nextId, hotelId },
    );
  };
  const [error, setError] = useState<RoomFieldError>();
  const nameRef = useRef<HTMLInputElement>(null);
  const capacityRef = useRef<HTMLDivElement>(null);

  const name = nameDraft ?? room?.name ?? '';
  const capacity = capacityDraft ?? room?.capacity ?? 2;
  const trimmed = name.trim();
  const duplicate =
    trimmed.length > 0 &&
    Boolean(
      rooms.data?.some(
        (other) =>
          other.status === 'Active' &&
          other.roomId !== room?.roomId &&
          other.name.toLowerCase() === trimmed.toLowerCase(),
      ),
    );

  const focusField = (wrong: RoomFieldError) => {
    if (fieldOf(wrong) === 'name') {
      nameRef.current?.focus();
    } else {
      capacityRef.current?.querySelector('input')?.focus();
    }
  };

  return {
    /** The version the user had seen when they began to type. */
    seen,
    roomId,
    /** Raw touched fields for pure computation (`roomEditOf`). */
    touched: { name: nameDraft, capacity: capacityDraft },
    name,
    capacity,
    duplicate,
    error,
    nameRef,
    capacityRef,
    /** The user has entered something that no save and no `clear` took back. */
    typed: nameDraft !== undefined || capacityDraft !== undefined,
    rename(value: string) {
      write({ name: value, capacity: capacityDraft });
      if (error === 'empty' || error === 'long') {
        setError(undefined);
      }
    },
    resize(value: number) {
      write({ name: nameDraft, capacity: value });
      if (error === 'invalid') {
        setError(undefined);
      }
    },
    /** Updates the draft while typing in NumberInput, before it commits on blur. */
    typeCapacity(raw: string) {
      const cleaned = raw.trim();
      const parsed = cleaned === '' ? Number.NaN : Number(cleaned);
      write({ name: nameDraft, capacity: parsed });
      if (error === 'invalid') {
        setError(undefined);
      }
    },
    clear() {
      keep(undefined);
      setError(undefined);
    },
    /**
     * A save of these values is done: compare only fields the user touched (F2). What still equals what was sent goes;
     * anything else stays (with a new id for a new room, or updated to the version this save produced when nobody else
     * changed it, F1).
     */
    clearSent(sent: { name: string; capacity: number }, outcome?: 'done' | 'changed', answer?: Answer) {
      const nameMatches = nameDraft === undefined || nameDraft.trim() === sent.name;
      const capacityMatches = capacityDraft === undefined || capacityDraft === sent.capacity;
      if (nameMatches && capacityMatches) {
        if (!room) {
          setFallbackId(crypto.randomUUID());
        }
        keep(undefined);
        setError(undefined);
      } else if (!room && (nameDraft !== undefined || capacityDraft !== undefined)) {
        const nextId = crypto.randomUUID();
        setFallbackId(nextId);
        keep({ name: nameDraft, capacity: capacityDraft, version: undefined, id: nextId, hotelId });
      } else if (room && outcome === 'done' && answer?.kind === 'done' && answer.version) {
        keep({ name: nameDraft, capacity: capacityDraft, version: answer.version, hotelId });
      }
    },
    /** The server refused a field: keep everything typed and put the error at its field. */
    refuse(wrong: RoomFieldError) {
      setError(wrong);
      focusField(wrong);
    },
    /** Values ready to send, or `undefined` with the error at the invalid field. */
    checked() {
      const wrong = roomDraftError(name, capacity);
      setError(wrong);
      if (wrong) {
        focusField(wrong);
        return undefined;
      }

      return { name: trimmed, capacity };
    },
  };
}

export type RoomDraft = ReturnType<typeof useRoomDraft>;
