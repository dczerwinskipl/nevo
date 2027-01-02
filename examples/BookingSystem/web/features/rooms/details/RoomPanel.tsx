import { Alert, Button, EmptyState, Skeleton } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { DoorOpen } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { isForbidden } from '../../../shared/api/answer';
import { useHotel } from '../../../shared/hotel';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { useContentHotel } from '../../../shared/panel/useContentHotel';
import { useFocusWhenReplaced } from '../../../shared/panel/useFocusWhenReplaced';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { useRooms, type Room } from '../read-model';
import { UnsavableRoom } from '../UnsavableRoom';
import { keptRoomOf, useRoomDraft, type KeptRoom } from '../useRoomDraft';
import { RoomEditForm } from './RoomEditForm';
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

function RoomOutOfUse({
  replacesForm,
  name,
  rightsUnknown,
}: {
  replacesForm: boolean;
  name: string;
  rightsUnknown: boolean;
}) {
  const { t } = useTranslation();
  const { retryRights } = useHotel();
  const ref = useFocusWhenReplaced(replacesForm);
  const recovery = useRoomRecovery({ name });

  return (
    <PanelBody>
      <div className="grid gap-4" ref={ref}>
        {rightsUnknown ? (
          <Alert
            actions={retryRights ? <RetryButton onRetry={retryRights} /> : undefined}
            role="alert"
            title={t('rooms.failed')}
            tone="danger"
          />
        ) : (
          <RecoveryNotice of={recovery} />
        )}
        <Alert title={t('rooms.gone')} tone="attention" />
      </div>
    </PanelBody>
  );
}

/**
 * A room of the panel with what is typed for it. The form stays for a room that is out of use when something was typed,
 * so that it can still be read, or when the room was taken out of use from here and the panel is about to close.
 */
function OpenRoom({ room, rightsUnknown }: { room: Room; rightsUnknown: boolean }) {
  const step = useStep();
  const store = useStepStore();
  const added = store.note(step) === 'added';
  const dismissAdded = () => {
    if (store.note(step) === 'added') {
      store.setNote(step, undefined);
    }
  };
  const draft = useRoomDraft(room);
  const [takenHere, setTakenHere] = useState(false);

  const form = room.status === 'Active' || takenHere || draft.typed;
  const [openedWithForm] = useState(form);

  return form ? (
    <RoomEditForm
      added={added}
      dismissAdded={dismissAdded}
      draft={draft}
      onDeactivated={() => setTakenHere(true)}
      room={room}
      takenHere={takenHere}
    />
  ) : (
    <RoomOutOfUse name={room.name} replacesForm={openedWithForm} rightsUnknown={rightsUnknown} />
  );
}

function UnsavableRoomOfAddress({ title, typed }: { title: string; typed: KeptRoom }) {
  const { t } = useTranslation();
  const recovery = useRoomRecovery({ name: typed.name ?? t('rooms.one') });

  return <UnsavableRoom recovery={recovery} title={title} typed={typed} />;
}

/** A room the chosen hotel does not have counts as not there; the hotel stays. */
export function RoomPanel({ params }: { params: PanelParams }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { rooms, data, room } = useRoom(params);
  const { may, retryRights } = useHotel();
  const step = useStep();
  const store = useStepStore();
  const kept = keptRoomOf(store.draft(step));
  // What was typed or sent names its hotel, which the application changes to, also when another one was chosen since.
  const sentFor = store.unfinished(step)?.contents.hotelId;
  const ofHotel = kept?.hotelId ?? (typeof sentFor === 'string' ? sentFor : undefined);
  const hotel = useContentHotel(ofHotel);
  const changing = ofHotel !== undefined && hotel === 'unknown';
  // An unknown right is neither given nor missing (N8): wait for rights before sending or forgetting anything.
  const rightsUnknown = may('rooms.read') === undefined || may('rooms.manage') === undefined;
  const lost =
    !changing && !rightsUnknown && (hotel === 'not-here' || may('rooms.read') === false || isForbidden(rooms.error));
  // What was sent may hold a value the user did not type: it goes with the right.
  useEffect(() => {
    if (lost) {
      store.forget(step);
    }
  }, [lost, store, step]);

  if (changing) {
    return (
      <PanelBody>
        <Skeleton className="h-24" />
      </PanelBody>
    );
  }
  if (rightsUnknown && ofHotel !== undefined && hotel === 'not-here') {
    return (
      <PanelBody>
        <Alert
          actions={retryRights ? <RetryButton onRetry={retryRights} /> : undefined}
          role="alert"
          title={t('rooms.failed')}
          tone="danger"
        />
      </PanelBody>
    );
  }
  if (kept && lost) {
    return <UnsavableRoomOfAddress title={t('noLongerAllowed.title')} typed={kept} />;
  }
  if (data && !room && kept) {
    return <UnsavableRoomOfAddress title={t('rooms.notHere')} typed={kept} />;
  }
  if (room) {
    return <OpenRoom key={room.roomId} rightsUnknown={rightsUnknown} room={room} />;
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
