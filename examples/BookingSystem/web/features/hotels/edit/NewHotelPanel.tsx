import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRecovery } from '../../../shared/step/useRecovery';
import { HotelFailure } from './HotelFailure';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { addHotelOperation } from './operations';
import { useAddHotel } from './useAddHotel';
import { useHotelChange } from './useHotelChange';
import { useNameDraft } from './useNameDraft';

export function NewHotelPanel() {
  const { t } = useTranslation();
  const { managed } = useHotel();
  const draft = useNameDraft('');
  const change = useHotelChange();
  const recovery = useRecovery([
    {
      operation: addHotelOperation,
      action: t('hotels.add'),
      done: (sent: { name: string }) => t('hotels.added', { name: sent.name }),
      read: async ({ hotelId }: { hotelId: string }) => {
        await change.readAgain();

        return change.hotelVersion(hotelId);
      },
      settled: (sent: { name: string }) => draft.clearSent(sent.name),
      failed: (answer) => change.report('add', answer),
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
