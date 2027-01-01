import { useRef, useState } from 'react';

import { useHotel } from '../../../shared/hotel';
import { isRecord } from '../../../shared/step/steps';
import { useStepDraft } from '../../../shared/step/useStepDraft';
import { useRooms, type Room } from '../read-model';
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

/** What is typed into the room form. It stays after a refusal; `clear` goes back to the present values. */
export function useRoomDraft(room?: Room, initial?: { name: string; capacity: number }) {
  const { hotelId } = useHotel();
  const rooms = useRooms(hotelId);
  const [kept, keep] = useStepDraft(keptRoomOf);
  const [fields, setFields] = useState<{ name?: string; capacity?: number }>(() => ({
    name: initial?.name ?? kept?.name,
    capacity: initial?.capacity ?? kept?.capacity,
  }));
  const [roomId] = useState(() => room?.roomId ?? kept?.id ?? crypto.randomUUID());
  const [seen, setSeen] = useState(kept?.version);
  const { name: nameDraft, capacity: capacityDraft } = fields;
  const write = (next: typeof fields) => {
    setFields(next);
    const version = seen ?? room?.version;
    setSeen(next.name === undefined && next.capacity === undefined ? undefined : version);
    keep(
      next.name === undefined && next.capacity === undefined
        ? undefined
        : { ...next, version, id: room ? undefined : roomId, hotelId },
    );
  };
  const setNameDraft = (name: string | undefined) => write({ ...fields, name });
  const setCapacityDraft = (capacity: number | undefined) => write({ ...fields, capacity });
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
    name,
    capacity,
    duplicate,
    error,
    nameRef,
    capacityRef,
    /** The user has entered something that no save and no `clear` took back. */
    typed: nameDraft !== undefined || capacityDraft !== undefined,
    unchanged: room !== undefined && trimmed === room.name && capacity === room.capacity,
    rename(value: string) {
      setNameDraft(value);
      if (error === 'empty' || error === 'long') {
        setError(undefined);
      }
    },
    resize(value: number) {
      setCapacityDraft(value);
      if (error === 'invalid') {
        setError(undefined);
      }
    },
    /** Updates the draft while typing in NumberInput, before it commits on blur. */
    typeCapacity(raw: string) {
      const cleaned = raw.trim();
      const parsed = cleaned === '' ? Number.NaN : Number(cleaned);
      setCapacityDraft(parsed);
      if (error === 'invalid') {
        setError(undefined);
      }
    },
    clear() {
      write({});
      setError(undefined);
    },
    /** A save of these values is done: what still equals them goes, anything else stays. */
    clearSent(sent: { name: string; capacity: number }) {
      if (trimmed === sent.name && capacity === sent.capacity) {
        this.clear();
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
