import { Field, InlineNote, NumberInput, TextInput } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { PresentValue } from '../../../shared/panel/PresentValue';
import { MAX_ROOM_NAME } from './roomRefusal';
import type { RoomDraft } from './useRoomDraft';

/** The two fields of a room, shared by "Add room" and the room panel. */
export function RoomFields({
  draft,
  busy,
  locked = false,
  present,
  onSubmit,
}: {
  draft: RoomDraft;
  busy: boolean;
  /** Nothing can be saved any more: what was typed stays readable. */
  locked?: boolean;
  /** The present values that are not what the fields hold. */
  present?: { name?: string; capacity?: number };
  onSubmit: () => void;
}) {
  const { t } = useTranslation();
  const { nameRef, capacityRef, ...fields } = draft;
  const nameError = fields.error === 'long' || fields.error === 'empty';

  return (
    <form
      className="grid min-w-0 gap-5"
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        if (!busy) {
          onSubmit();
        }
      }}
    >
      <Field invalid={nameError}>
        <Field.Label>{t('rooms.name')}</Field.Label>
        <TextInput
          ref={nameRef}
          autoComplete="off"
          maxLength={MAX_ROOM_NAME}
          placeholder={t('rooms.example')}
          readOnly={busy || locked}
          value={fields.name}
          onChange={(event) => fields.rename(event.target.value)}
        />
        {nameError ? <Field.Error>{t(fields.error === 'long' ? 'rooms.long' : 'rooms.empty')}</Field.Error> : null}
        <PresentValue value={present?.name} />
        {fields.duplicate ? <InlineNote>{t('rooms.duplicate')}</InlineNote> : null}
      </Field>
      <div
        ref={capacityRef}
        onInput={(event) => {
          if (!busy && !locked && event.target instanceof HTMLInputElement) {
            fields.typeCapacity(event.target.value);
          }
        }}
      >
        <Field invalid={fields.error === 'invalid'} className="grid-cols-[minmax(0,1fr)_8rem] items-center">
          <Field.Label>{t('rooms.capacity')}</Field.Label>
          {/* Workaround until Nevo UI centres the value of NumberInput when showSteppers is set. */}
          <NumberInput
            className="[&_input]:text-center"
            minValue={1}
            readOnly={busy || locked}
            value={fields.capacity}
            onChange={fields.resize}
            showSteppers
            decrementAriaLabel={t('reservations.fewerPeople')}
            incrementAriaLabel={t('reservations.morePeople')}
          />
          <PresentValue className="col-span-2" value={present?.capacity} />
          {fields.error === 'invalid' ? <Field.Error className="col-span-2">{t('rooms.invalid')}</Field.Error> : null}
        </Field>
      </div>
      {/* Browsers only submit a multi-input form on Enter when it contains a submit control. */}
      <button aria-hidden="true" className="sr-only" tabIndex={-1} type="submit" />
    </form>
  );
}
