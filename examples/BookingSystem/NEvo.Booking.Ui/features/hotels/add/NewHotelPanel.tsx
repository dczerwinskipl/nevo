import { Alert } from '@nevo/ui';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { Translated } from '../../../shared/panel/failures';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { HotelFailure } from '../HotelFailure';
import { useHotelStep, type HotelStep } from '../hotelStep';
import { NameField } from '../NameField';
import { isTaken } from '../nameRules';
import { addHotelOperation } from '../operations';
import { useAfterHotelChange } from '../read-model';
import { UnsavableHotel } from '../UnsavableHotel';
import { keptNameOf, useNameDraft, type NameDraft } from '../useNameDraft';
import { useAddHotel } from './useAddHotel';

function useAddHotelRecovery(draft?: NameDraft, stepState?: HotelStep) {
  const { t } = useTranslation();
  const { readAgain, hotelVersion } = useAfterHotelChange();

  return useRecovery([
    {
      operation: addHotelOperation,
      action: t('hotels.add'),
      told: stepState?.busy !== undefined || stepState?.failure?.action === 'add',
      done: (sent: { name: string }) => t('hotels.added', { name: sent.name }),
      read: async ({ hotelId }: { hotelId: string }) => {
        await readAgain();

        return hotelVersion(hotelId);
      },
      settled: (sent: { name: string }, outcome, answer) => draft?.clearSent(sent.name, outcome, answer),
      failed:
        stepState &&
        ((answer) => {
          stepState.report('add', answer);
          void readAgain();
        }),
      lost: (sent: { name: string }) => ({ title: <Translated id="hotels.saveFailed" />, subject: sent.name }),
    },
  ]);
}

export function NewHotelPanel() {
  const { managesAll, may } = useHotel();
  const step = useStep();
  const store = useStepStore();
  const kept = keptNameOf(store.draft(step));
  // An unknown right is neither given nor missing (N8): wait for rights before sending or forgetting anything.
  const rightsUnknown = may('hotels.manage') === undefined;
  const lost = !rightsUnknown && !managesAll;
  useEffect(() => {
    if (lost) {
      store.forget(step);
    }
  }, [lost, store, step]);

  return kept && lost ? <UnsavableNewHotel typed={kept.name} /> : <NewHotelForm rightsUnknown={rightsUnknown} />;
}

function UnsavableNewHotel({ typed }: { typed: string }) {
  const { t } = useTranslation();
  const recovery = useAddHotelRecovery();

  return <UnsavableHotel recovery={recovery} title={t('noLongerAllowed.title')} typed={typed} />;
}

function NewHotelForm({ rightsUnknown }: { rightsUnknown: boolean }) {
  const { t } = useTranslation();
  const { managed, retryRights } = useHotel();
  const draft = useNameDraft('');
  const stepState = useHotelStep();
  const recovery = useAddHotelRecovery(draft, stepState);
  const { hotelId, add, readOnly } = useAddHotel(draft, stepState);

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[
            {
              id: 'add',
              label: t('hotels.add'),
              busyLabel: t('hotels.saving'),
              disabled: rightsUnknown,
              onPress: () => void (!rightsUnknown && add()),
            },
          ]}
          busy={stepState.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={
            stepState.failure && {
              action: stepState.failure.action,
              content: <HotelFailure failure={stepState.failure} onRead={() => void readOnly()} />,
            }
          }
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        {rightsUnknown ? (
          <Alert
            actions={retryRights ? <RetryButton onRetry={retryRights} /> : undefined}
            role="alert"
            title={t('hotelsUnreadable')}
            tone="danger"
          />
        ) : (
          <RecoveryNotice of={recovery} />
        )}
        <NameField
          busy={stepState.busy !== undefined || recovery.running || rightsUnknown}
          draft={draft}
          note={t('hotels.givesNoRights')}
          onSubmit={() => void (!recovery.running && !rightsUnknown && add())}
          taken={isTaken(draft.name, managed, hotelId)}
        />
      </div>
    </PanelBody>
  );
}
