import { Field, InlineNote, NumberInput, TextInput } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useRoomReservationsState } from '../../reservations/read-model';
import type { Room } from '../read-model';
import { CurrentStays } from './CurrentStays';
import { deactivateQuestion } from './deactivateQuestion';
import { MAX_ROOM_NAME } from './roomRefusal';
import { RoomFailure } from './RoomFailure';
import { useAddRoom } from './useAddRoom';
import { useDeactivateRoom } from './useDeactivateRoom';
import { useRoomChange } from './useRoomChange';
import { useRoomDraft } from './useRoomDraft';
import { useSaveRoom } from './useSaveRoom';

export function RoomForm({ room }: { room?: Room }) {
  const { t } = useTranslation();
  const { hotelId, may } = useHotel();
  const draft = useRoomDraft(room);
  const change = useRoomChange();
  const addRoom = useAddRoom(hotelId, draft, change);
  const saveRoom = useSaveRoom(room, draft, change);
  const deactivate = useDeactivateRoom(room, change);

  const canReadReservations = may('reservations.read') !== false;
  const stays = useRoomReservationsState(canReadReservations ? room?.hotelId : undefined, room?.roomId);
  const locked = change.failure?.kind === 'inactive' || change.failure?.kind === 'gone';

  const actions: BarAction[] = [
    {
      id: 'save',
      label: t(room ? 'rooms.save' : 'rooms.add'),
      busyLabel: t('rooms.saving'),
      disabled: locked || draft.unchanged,
      onPress: () => void (room ? saveRoom() : addRoom.add()),
    },
  ];
  if (room) {
    actions.push({
      id: 'take',
      label: t('rooms.take'),
      variant: 'secondary',
      disabled: locked,
      question: {
        text: deactivateQuestion(stays.rows, t),
        confirm: t('rooms.confirm'),
        keep: t('rooms.keep'),
      },
      onPress: () => void deactivate(),
    });
  }

  const nameError = draft.error === 'long' || draft.error === 'empty';
  const onRead = () => void (room ? change.readOnly(room.hotelId) : addRoom.readOnly());

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={actions}
          busy={change.busy}
          message={
            change.failure
              ? {
                  action: change.failure.action,
                  content: <RoomFailure failure={change.failure} onRead={onRead} />,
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
            ref={draft.nameField}
            autoComplete="off"
            maxLength={MAX_ROOM_NAME}
            placeholder={t('rooms.example')}
            value={draft.name}
            onChange={(event) => draft.rename(event.target.value)}
          />
          {nameError ? <Field.Error>{t(draft.error === 'long' ? 'rooms.long' : 'rooms.empty')}</Field.Error> : null}
          {draft.duplicate ? <InlineNote>{t('rooms.duplicate')}</InlineNote> : null}
        </Field>
        <div ref={draft.capacityField}>
          <Field invalid={draft.error === 'invalid'} className="grid-cols-[minmax(0,1fr)_8rem] items-center">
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
            {draft.error === 'invalid' ? <Field.Error className="col-span-2">{t('rooms.invalid')}</Field.Error> : null}
          </Field>
        </div>
        {room ? <CurrentStays loading={stays.loading} rows={stays.rows} /> : null}
      </div>
    </PanelBody>
  );
}
