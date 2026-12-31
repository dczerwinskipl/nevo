import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRecovery } from '../../../shared/step/useRecovery';
import type { useAddedHotel } from '../add/useAddedHotel';
import { HotelReviewNotice } from '../name/HotelReviewNotice';
import { useRoomCount } from '../useRoomCount';
import { HotelFailure } from './HotelFailure';
import { hotelNoticeOf } from './hotelNotice';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { useDeleteHotel } from './useDeleteHotel';
import { useHotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';
import { useSaveName } from './useSaveName';

/** A hotel of the list: its name, and deleting it when it has one. */
export function HotelForm({
  hotel,
  draft,
  listed,
  added,
}: {
  hotel: ManagedHotel;
  draft: NameDraft;
  /** False for a hotel that left the list while something was typed for it. */
  listed: boolean;
  added: ReturnType<typeof useAddedHotel>;
}) {
  const { t } = useTranslation();
  const { managed, managesAll } = useHotel();
  const rooms = useRoomCount(hotel);
  const change = useHotelChange();
  const save = useSaveName(hotel, draft, change, added.dismiss);
  const { remove, refusedForRooms } = useDeleteHotel(hotel, change, () => {
    draft.clear();
    added.dismiss();
  });

  const recovery = useRecovery({
    form: 'hotel',
    first: {
      action: t('hotels.save'),
      done: (sent) => t('hotels.saved', { name: sent ?? hotel.name }),
    },
    second: {
      action: t('hotels.delete'),
      done: () =>
        t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', {
          name: hotel.name,
        }),
    },
    settled: (sent) => draft.clearSent(sent),
  });

  const notice = hotelNoticeOf({
    listed,
    present: hotel.name,
    failure: change.failure,
    reviewing: change.reviewing,
    added: added.added,
    busy: change.busy !== undefined,
  });
  const gone = notice.kind === 'gone';
  const compare = notice.kind !== 'gone' && notice.compare;
  const differs = draft.name !== (hotel.name ?? '');

  const submit = () => void save();
  const discard = () => {
    draft.clear();
    added.dismiss();
    change.dismiss();
    draft.fieldRef.current?.focus();
  };

  const hasRooms = typeof rooms === 'number' && rooms > 0;
  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('hotels.save'),
      busyLabel: t('hotels.saving'),
      disabled: gone || (hotel.name !== undefined && draft.name === hotel.name),
      onPress: submit,
    },
    ...(hotel.name && !gone
      ? [
          {
            id: 'delete',
            label: t('hotels.delete'),
            busyLabel: t('hotels.deleting'),
            variant: 'secondary' as const,
            disabled: hasRooms || refusedForRooms,
            // While the refusal message is on the screen, it says it; once gone, the reason stands under the button.
            reason: (hasRooms || refusedForRooms) && change.failure?.kind !== 'has-rooms' ? t('hotels.roomsForGood') : undefined,
            question: {
              text: t(managesAll ? 'hotels.disappears' : 'hotels.losesName'),
              confirm: t('hotels.delete'),
              keep: t('hotels.keep'),
              about: String(change.conflicts),
            },
            onPress: () => void remove(),
          },
        ]
      : []),
  ];

  const onRead = () => void change.readOnly();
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
          busy={change.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={message()}
          state={hotel.name}
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <RecoveryNotice of={recovery} />
        <NameField
          busy={change.busy !== undefined || recovery.running || gone}
          draft={draft}
          note={t('hotels.seenBy')}
          onSubmit={() => void (!gone && !recovery.running && submit())}
          present={compare && differs ? hotel.name : undefined}
          taken={draft.name !== hotel.name && isTaken(draft.name, managed, hotel.hotelId)}
        />
      </div>
    </PanelBody>
  );
}
