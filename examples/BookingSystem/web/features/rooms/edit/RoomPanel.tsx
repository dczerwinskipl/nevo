import { Alert, Button, EmptyState, Skeleton } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { DoorOpen } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { isForbidden } from '../../../shared/api/answer';
import { useHotel } from '../../../shared/hotel';
import { madeUpTypedFor } from '../../../shared/made-up';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { useFocusWhenReplaced } from '../../../shared/panel/useFocusWhenReplaced';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { useRooms, type Room } from '../read-model';
import { RoomEditForm } from './RoomEditForm';
import { keptRoomOf, useRoomDraft, type KeptRoom } from './useRoomDraft';
import { useRoomRecovery } from './useRoomRecovery';

/** The room of the panel among those of the chosen hotel. */
function useRoom({ id }: PanelParams) {
  const { hotelId, may } = useHotel();
  // Without the right nothing is asked for.
  const rooms = useRooms(may('rooms.read') === false ? undefined : hotelId);
  const { data } = rooms;

  return { rooms, data, room: data?.find((room) => room.roomId === id) };
}

export function useRoomTitle(params: PanelParams) {
  const { t } = useTranslation();

  return useRoom(params).room?.name ?? t('rooms.one');
}

function RoomOutOfUse({ replacesForm, name }: { replacesForm: boolean; name: string }) {
  const { t } = useTranslation();
  const ref = useFocusWhenReplaced(replacesForm);
  const recovery = useRoomRecovery({ name });

  return (
    <PanelBody>
      <div className="grid gap-4" ref={ref}>
        <RecoveryNotice of={recovery} />
        <Alert title={t('rooms.gone')} tone="attention" />
      </div>
    </PanelBody>
  );
}

/** A draft whose room may not be read, or is not there: only what the user entered stays (N8). */
function UnsavableRoom({ title, typed }: { title: string; typed: KeptRoom }) {
  const { t } = useTranslation();
  const entries: (readonly [string, string | number])[] = [];
  if (typed.name !== undefined) {
    entries.push([t('rooms.name'), typed.name]);
  }
  if (typed.capacity !== undefined) {
    entries.push([t('rooms.capacity'), typed.capacity]);
  }

  return (
    <PanelBody>
      <KeptEntries entries={entries} hint={t('review.kept')} title={title} />
    </PanelBody>
  );
}

/**
 * A room of the panel with what is typed for it. The form stays for a room that is out of use when something was typed,
 * so that it can still be read, or when the room was taken out of use from here and the panel is about to close.
 */
function OpenRoom({ room }: { room: Room }) {
  const [added] = useState(() => madeUpTypedFor(room.roomId));
  const draft = useRoomDraft(room, added);
  const [takenHere, setTakenHere] = useState(false);

  const form = room.status === 'Active' || takenHere || draft.typed;
  const [openedWithForm] = useState(form);

  return form ? (
    <RoomEditForm
      added={added !== undefined}
      draft={draft}
      onDeactivated={() => setTakenHere(true)}
      room={room}
      takenHere={takenHere}
    />
  ) : (
    <RoomOutOfUse name={room.name} replacesForm={openedWithForm} />
  );
}

/** A room the chosen hotel does not have counts as not there; the hotel stays. */
export function RoomPanel({ params }: { params: PanelParams }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { rooms, data, room } = useRoom(params);
  const { hotelId, may } = useHotel();
  const step = useStep();
  const store = useStepStore();
  const kept = keptRoomOf(store.draft(step));
  // The right to read was lost in the hotel of the draft: also when another hotel is chosen since.
  const lost =
    may('rooms.read') === false || isForbidden(rooms.error) || (kept?.hotelId !== undefined && kept.hotelId !== hotelId);
  // What was sent may hold a value the user did not type: it goes with the right.
  useEffect(() => {
    if (lost) {
      store.forget(step);
    }
  }, [lost, store, step]);

  if (kept && lost) {
    return <UnsavableRoom title={t('noLongerAllowed.title')} typed={kept} />;
  }
  if (data && !room && kept) {
    return <UnsavableRoom title={t('rooms.notHere')} typed={kept} />;
  }
  if (room) {
    return <OpenRoom key={room.roomId} room={room} />;
  }

  return (
    <PanelBody>
      {data ? (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={() => void navigate({ to: '/rooms', search: true })}>
              {t('rooms.back')}
            </Button>
          }
          icon={DoorOpen}
          title={t('rooms.notHere')}
          variant="pane"
        />
      ) : rooms.isError ? (
        <Alert
          actions={<RetryButton onRetry={() => void rooms.refetch()} />}
          role="alert"
          title={t(isForbidden(rooms.error) ? 'noLongerAllowed.title' : 'rooms.failed')}
          tone="danger"
        >
          {isForbidden(rooms.error) ? t('noLongerAllowed.hint') : undefined}
        </Alert>
      ) : (
        <Skeleton className="h-24" />
      )}
    </PanelBody>
  );
}
