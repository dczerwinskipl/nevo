import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { Translated } from '../../../shared/panel/failures';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { HotelFailure } from './HotelFailure';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { addHotelOperation } from './operations';
import { useAddHotel } from './useAddHotel';
import { UnsavableHotel } from './UnsavableHotel';
import { useHotelChange } from './useHotelChange';
import { keptNameOf, useNameDraft } from './useNameDraft';

export function NewHotelPanel() {
  const { t } = useTranslation();
  const { managesAll } = useHotel();
  const step = useStep();
  const store = useStepStore();
  const kept = keptNameOf(store.draft(step));
  // Adding needs the right for all hotels.
  const lost = !managesAll;
  useEffect(() => {
    if (lost) {
      store.forget(step);
    }
  }, [lost, store, step]);

  return kept && lost ? (
    <UnsavableHotel hotelId={kept.hotelId} title={t('noLongerAllowed.title')} typed={kept.name} />
  ) : (
    <NewHotelForm />
  );
}

function NewHotelForm() {
  const { t } = useTranslation();
  const { managed } = useHotel();
  const draft = useNameDraft('');
  const change = useHotelChange();
  const recovery = useRecovery([
    {
      operation: addHotelOperation,
      action: t('hotels.add'),
      told: change.busy !== undefined || change.failure?.action === 'add',
      done: (sent: { name: string }) => t('hotels.added', { name: sent.name }),
      read: async ({ hotelId }: { hotelId: string }) => {
        await change.readAgain();

        return change.hotelVersion(hotelId);
      },
      settled: (sent: { name: string }) => draft.clearSent(sent.name),
      failed: (answer) => change.report('add', answer),
      lost: (sent: { name: string }) => ({ title: <Translated id="hotels.saveFailed" />, subject: sent.name }),
    },
  ]);
  const { hotelId, add, readOnly } = useAddHotel(draft, change);

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[{ id: 'add', label: t('hotels.add'), busyLabel: t('hotels.saving'), onPress: () => void add() }]}
          busy={change.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={
            change.failure && {
              action: change.failure.action,
              content: <HotelFailure failure={change.failure} onRead={() => void readOnly()} />,
            }
          }
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <RecoveryNotice of={recovery} />
        <NameField
          busy={change.busy !== undefined || recovery.running}
          draft={draft}
          note={t('hotels.givesNoRights')}
          onSubmit={() => void (!recovery.running && add())}
          taken={isTaken(draft.name, managed, hotelId)}
        />
      </div>
    </PanelBody>
  );
}
