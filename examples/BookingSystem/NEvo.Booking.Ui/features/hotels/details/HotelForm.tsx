import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useDeleteHotel } from '../delete/useDeleteHotel';
import { HotelFailure } from '../HotelFailure';
import { useHotelStep } from '../hotelStep';
import { HotelReviewNotice } from '../name/HotelReviewNotice';
import { useSaveName } from '../name/useSaveName';
import { NameField } from '../NameField';
import { isTaken } from '../nameRules';
import { useAfterHotelChange } from '../read-model';
import type { NameDraft } from '../useNameDraft';
import { useRoomCount } from '../useRoomCount';
import { hotelNoticeOf } from './hotelNotice';
import { useHotelRecovery } from './useHotelRecovery';

/** A hotel of the list: its name, and deleting it when it has one. */
export function HotelForm({
  hotel,
  draft,
  listed,
  added,
  dismissAdded,
}: {
  hotel: ManagedHotel;
  draft: NameDraft;
  /** False for a hotel that left the list while something was typed for it. */
  listed: boolean;
  /** True when "Add hotel" opened this panel for a hotel that was already added (S6). */
  added: boolean;
  dismissAdded: () => void;
}) {
  const { t } = useTranslation();
  const { managed, managesAll, may } = useHotel();
  const rooms = useRoomCount(hotel);
  const { readAgain } = useAfterHotelChange();
  const stepState = useHotelStep({
    changedSinceSeen: draft.seen !== undefined && draft.seen !== hotel.version,
  });
  const save = useSaveName(hotel, draft, stepState, dismissAdded);
  const { remove, refusedForRooms } = useDeleteHotel(hotel, stepState, () => {
    draft.clear();
    dismissAdded();
  });

  const notice = hotelNoticeOf({
    listed,
    present: hotel.name,
    failure: stepState.failure,
    reviewing: stepState.reviewing,
    added,
    busy: stepState.busy !== undefined,
  });
  const gone = notice.kind === 'gone';
  const compare = notice.kind !== 'gone' && notice.compare;
  const differs = draft.name !== (hotel.name ?? '');
  const recovery = useHotelRecovery({ name: hotel.name ?? '', draft, stepState });
  const rightsUnknown = may('hotels.manage') === undefined;

  const submit = () => void save();
  const discard = () => {
    draft.clear();
    dismissAdded();
    stepState.dismiss();
    draft.fieldRef.current?.focus();
  };

  const hasRooms = typeof rooms === 'number' && rooms > 0;
  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('hotels.save'),
      busyLabel: t('hotels.saving'),
      disabled: gone || rightsUnknown || (hotel.name !== undefined && draft.name === hotel.name),
      onPress: submit,
    },
    ...(hotel.name && !gone
      ? [
          {
            id: 'delete',
            label: t('hotels.delete'),
            busyLabel: t('hotels.deleting'),
            variant: 'secondary' as const,
            disabled: rightsUnknown || hasRooms || refusedForRooms,
            // While the refusal message is on the screen, it says it; once gone, the reason stands under the button.
            reason:
              (hasRooms || refusedForRooms) && stepState.failure?.kind !== 'has-rooms'
                ? t('hotels.roomsForGood')
                : undefined,
            question: {
              text: t(managesAll ? 'hotels.disappears' : 'hotels.losesName'),
              confirm: t('hotels.delete'),
              keep: t('hotels.keep'),
              about: `${hotel.version ?? ''}:${stepState.conflicts}`,
            },
            onPress: () => void remove(),
          },
        ]
      : []),
  ];

  const onRead = () => {
    const pressed = stepState.press();
    void readAgain().then((read) => {
      if (read && !pressed.overtaken() && !pressed.left()) {
        stepState.setFailure(undefined);
      }
    });
  };

  const message = () => {
    switch (notice.kind) {
      case 'none':
        return undefined;
      case 'gone': {
        const failure = { action: 'save', kind: 'gone' } as const;

        return { action: 'save', content: <HotelFailure failure={failure} kept={draft.typed} onRead={onRead} /> };
      }
      case 'failure':
        return {
          action: notice.failure.action,
          content: (
            <HotelFailure
              failure={notice.failure}
              kept={draft.typed}
              onDiscard={compare && draft.typed && differs ? discard : undefined}
              onRead={onRead}
            />
          ),
        };
      default:
        return {
          action: notice.action,
          content: (
            <HotelReviewNotice
              action={notice.action}
              differs={differs}
              kind={notice.kind}
              onDiscard={discard}
              typed={draft.typed}
            />
          ),
        };
    }
  };

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={actions}
          busy={stepState.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={message()}
          state={hotel.name}
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <RecoveryNotice of={recovery} />
        <NameField
          busy={stepState.busy !== undefined || recovery.running || gone}
          draft={draft}
          note={t('hotels.seenBy')}
          onSubmit={() => void (!gone && !recovery.running && !rightsUnknown && submit())}
          present={compare && differs ? hotel.name : undefined}
          taken={draft.name !== hotel.name && isTaken(draft.name, managed, hotel.hotelId)}
        />
      </div>
    </PanelBody>
  );
}
