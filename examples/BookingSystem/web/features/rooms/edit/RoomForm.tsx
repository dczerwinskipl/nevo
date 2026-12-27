import { Alert, Field, InlineNote, NumberInput, TextInput } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useRoomReservations } from '../../reservations/read-model';
import type { Room } from '../read-model';
import { CurrentStays } from './CurrentStays';
import { useRoomDraft } from './useRoomDraft';

export function RoomForm({ room }: { room?: Room }) {
  const { t } = useTranslation();
  const { may } = useHotel();
  const draft = useRoomDraft(room);
  const { error } = draft;
  const rows = useRoomReservations(may('reservations.read') === false ? undefined : room?.hotelId, room?.roomId);
  const count = rows?.filter((row) => row.status === 'Pending').length ?? 0;
  const actions: BarAction[] = [
    {
      id: 'save',
      label: t(room ? 'rooms.save' : 'rooms.add'),
      disabled: draft.disabled || draft.unchanged,
      onPress: () => draft.submit('save'),
    },
  ];
  if (room) {
    actions.push({
      id: 'take',
      label: t('rooms.take'),
      variant: 'secondary',
      disabled: draft.disabled,
      question: {
        text: [
          t('rooms.warning'),
          !rows ? t('rooms.unknown') : rows.length ? t('rooms.valid') : '',
          count ? t('rooms.pending', { count }) : '',
          count ? t('rooms.after') : '',
        ]
          .filter(Boolean)
          .join(' '),
        confirm: t('rooms.confirm'),
        keep: t('rooms.keep'),
      },
      onPress: () => draft.submit('take'),
    });
  }
  const nameError = error === 'long' || error === 'empty';
  const failure = error === 'take' || error === 'save' || error === 'gone';

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={actions}
          message={
            failure
              ? {
                  action: error === 'take' ? 'take' : 'save',
                  content: (
                    <Alert
                      role="alert"
                      tone="danger"
                      title={t(
                        error === 'gone' ? 'rooms.gone' : error === 'take' ? 'rooms.takeFailed' : 'rooms.failedSave',
                      )}
                    />
                  ),
                }
              : undefined
          }
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <Field invalid={nameError}>
          <Field.Label>{t('rooms.name')}</Field.Label>
          <TextInput
            autoComplete="off"
            maxLength={100}
            placeholder={t('rooms.example')}
            value={draft.name}
            onChange={(event) => draft.rename(event.target.value)}
          />
          {nameError ? <Field.Error>{t(error === 'long' ? 'rooms.long' : 'rooms.empty')}</Field.Error> : null}
          {draft.duplicate ? <InlineNote>{t('rooms.duplicate')}</InlineNote> : null}
        </Field>
        <Field invalid={error === 'invalid'} className="grid-cols-[minmax(0,1fr)_8rem] items-center">
          <Field.Label>{t('rooms.capacity')}</Field.Label>
          {/* Workaround until Nevo UI centres the value of NumberInput when showSteppers is set. */}
          <NumberInput
            className="[&_input]:text-center"
            minValue={1}
            value={draft.capacity}
            onChange={draft.resize}
            showSteppers
            decrementAriaLabel={t('reservations.fewerPeople')}
            incrementAriaLabel={t('reservations.morePeople')}
          />
          {error === 'invalid' ? <Field.Error className="col-span-2">{t('rooms.invalid')}</Field.Error> : null}
        </Field>
        {room ? <CurrentStays rows={rows} /> : null}
      </div>
    </PanelBody>
  );
}
