import { Alert, Skeleton } from '@nevo/ui';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import { useFailureHotel, useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { Translated } from '../../../shared/panel/failures';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { useContentHotel } from '../../../shared/panel/useContentHotel';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { addRoomOperation } from '../operations';
import { useAfterRoomChange } from '../read-model';
import { RoomFailure } from '../RoomFailure';
import { RoomFields } from '../RoomFields';
import { useRoomStep, type RoomStep } from '../roomStep';
import { UnsavableRoom } from '../UnsavableRoom';
import { keptRoomOf, useRoomDraft, type KeptRoom, type RoomDraft } from '../useRoomDraft';
import { useAddRoom } from './useAddRoom';

function useAddRoomRecovery(draft?: RoomDraft, stepState?: RoomStep) {
  const { t } = useTranslation();
  const { readAgain, version } = useAfterRoomChange();
  const failureHotel = useFailureHotel();

  return useRecovery([
    {
      operation: addRoomOperation,
      action: t('rooms.add'),
      told: stepState?.busy !== undefined || stepState?.failure?.action === 'save',
      done: (sent: { name: string }) => t('rooms.added', { room: sent.name }),
      read: async ({ hotelId, roomId }: { hotelId: string; roomId: string }) => {
        await readAgain(hotelId);

        return version(hotelId, roomId);
      },
      settled: (sent: { name: string; capacity: number }, outcome, answer) => draft?.clearSent(sent, outcome, answer),
      failed:
        stepState &&
        ((answer, sent: { hotelId: string }) => {
          stepState.report('save', answer);
          void readAgain(sent.hotelId);
        }),
      lost: (sent: { hotelId: string; name: string }) => ({
        title: <Translated id="rooms.failedSave" />,
        subject: sent.name,
        hotel: failureHotel(sent.hotelId),
      }),
    },
  ]);
}

export function NewRoomPanel() {
  const { t } = useTranslation();
  const { may, retryRights } = useHotel();
  const step = useStep();
  const store = useStepStore();
  const kept = keptRoomOf(store.draft(step));
  // The room was typed for a hotel, which the application changes to, also when another one was chosen since.
  const sentFor = store.unfinished(step)?.contents.hotelId;
  const ofHotel = kept?.hotelId ?? (typeof sentFor === 'string' ? sentFor : undefined);
  const hotel = useContentHotel(ofHotel);
  const changing = ofHotel !== undefined && hotel === 'unknown';
  // An unknown right is neither given nor missing (N8, Note 27322c68): never treat it as lost or forget the operation.
  const rightsUnknown = may('rooms.read') === undefined || may('rooms.manage') === undefined;
  const lost =
    !changing && !rightsUnknown && (hotel === 'not-here' || may('rooms.read') === false || may('rooms.manage') === false);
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

  return kept && lost ? (
    <UnsavableNewRoom typed={kept} />
  ) : (
    <NewRoomForm rightsUnknown={rightsUnknown} />
  );
}

function UnsavableNewRoom({ typed }: { typed: KeptRoom }) {
  const { t } = useTranslation();
  const recovery = useAddRoomRecovery();

  return <UnsavableRoom recovery={recovery} title={t('noLongerAllowed.title')} typed={typed} />;
}

function NewRoomForm({ rightsUnknown }: { rightsUnknown: boolean }) {
  const { t } = useTranslation();
  const { hotelId } = useHotel();
  const draft = useRoomDraft();
  const stepState = useRoomStep();
  const recovery = useAddRoomRecovery(draft, stepState);
  const addRoom = useAddRoom(hotelId, draft, stepState);
  const add = () => void (!rightsUnknown && addRoom.add());

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[
            {
              id: 'save',
              label: t('rooms.add'),
              busyLabel: t('rooms.saving'),
              disabled: rightsUnknown,
              onPress: add,
            },
          ]}
          busy={stepState.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={
            stepState.failure
              ? {
                  action: stepState.failure.action,
                  content: <RoomFailure failure={stepState.failure} onRead={() => void addRoom.readOnly()} />,
                }
              : undefined
          }
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <RecoveryNotice of={recovery} />
        <RoomFields busy={stepState.busy !== undefined || recovery.running} draft={draft} onSubmit={add} />
      </div>
    </PanelBody>
  );
}
