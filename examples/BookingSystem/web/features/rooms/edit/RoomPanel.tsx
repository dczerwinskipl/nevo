import { Alert, Button, EmptyState, Skeleton } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { DoorOpen } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { isForbidden } from '../../../shared/api/refusal';
import { useHotel } from '../../../shared/hotel';
import { madeUpTypedFor } from '../../../shared/made-up';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { useFocusWhenReplaced } from '../../../shared/panel/useFocusWhenReplaced';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRestoredDraft } from '../../../shared/step/restored';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useRooms, type Room } from '../read-model';
import { RoomEditForm } from './RoomEditForm';
import { useRoomDraft } from './useRoomDraft';

/** The room of the panel among those of the chosen hotel. */
function useRoom({ id }: PanelParams) {
  const rooms = useRooms(useHotel().hotelId);
  const data = isForbidden(rooms.error) ? undefined : rooms.data;

  return { rooms, data, room: data?.find((room) => room.roomId === id) };
}

export function useRoomTitle(params: PanelParams) {
  const { t } = useTranslation();

  return useRoom(params).room?.name ?? t('rooms.one');
}

function RoomOutOfUse({ replacesForm, name }: { replacesForm: boolean; name: string }) {
  const { t } = useTranslation();
  const ref = useFocusWhenReplaced(replacesForm);
  const recovery = useRecovery({
    form: 'room',
    first: { action: t('rooms.save'), done: (sent) => t('rooms.saved', { room: sent?.name ?? name }) },
    second: { action: t('rooms.take'), done: () => t('rooms.taken', { room: name }) },
  });

  return (
    <PanelBody>
      <div className="grid gap-4" ref={ref}>
        <RecoveryNotice of={recovery} />
        <Alert title={t('rooms.gone')} tone="attention" />
      </div>
    </PanelBody>
  );
}

/** A restored draft whose room may not be read, or is not there: only what was typed stays. */
function UnsavableRoom({ title, typed }: { title: string; typed: { name: string; capacity: number } }) {
  const { t } = useTranslation();

  return (
    <PanelBody>
      <KeptEntries
        entries={[
          [t('rooms.name'), typed.name],
          [t('rooms.capacity'), typed.capacity],
        ]}
        hint={t('review.kept')}
        title={title}
      />
    </PanelBody>
  );
}

/**
 * A room of the panel with what is typed for it. The form stays for a room that is out of use when something was typed,
 * so that it can still be read, or when the room was taken out of use from here and the panel is about to close.
 */
function OpenRoom({ room }: { room: Room }) {
  const [added] = useState(() => madeUpTypedFor(room.roomId));
  const restored = useRestoredDraft('room').draft;
  const draft = useRoomDraft(room, added ?? restored);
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
  const restored = useRestoredDraft('room');

  if (restored.draft && restored.rightLost) {
    return <UnsavableRoom title={t('noLongerAllowed.title')} typed={restored.draft} />;
  }
  if (data && !room && restored.draft) {
    return <UnsavableRoom title={t('rooms.notHere')} typed={restored.draft} />;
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
