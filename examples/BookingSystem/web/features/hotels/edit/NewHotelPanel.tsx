import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useMadeUpAdded } from '../add/useMadeUpAdded';
import { HotelFailure } from './HotelFailure';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { useAddHotel } from './useAddHotel';
import { useHotelChange } from './useHotelChange';
import { useNameDraft } from './useNameDraft';

export function NewHotelPanel() {
  const { t } = useTranslation();
  const { managed } = useHotel();
  const draft = useNameDraft('');
  const change = useHotelChange();
  const { hotelId, add, readOnly } = useAddHotel(draft, change);
  const openAdded = useMadeUpAdded();
  const submit = () => {
    if (!openAdded(draft.checked())) {
      void add();
    }
  };

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[{ id: 'add', label: t('hotels.add'), busyLabel: t('hotels.saving'), onPress: submit }]}
          busy={change.busy}
          message={
            change.failure && {
              action: change.failure.action,
              content: <HotelFailure failure={change.failure} onRead={() => void readOnly()} />,
            }
          }
        />
      }
    >
      <NameField
        busy={change.busy !== undefined}
        draft={draft}
        note={t('hotels.givesNoRights')}
        onSubmit={submit}
        taken={isTaken(draft.name, managed, hotelId)}
      />
    </PanelBody>
  );
}
