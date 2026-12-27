import { DescriptionList, InlineNote, Skeleton, Typography } from '@nevo/ui';
import { Navigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { isForbidden } from '../../../shared/api/refusal';
import { roomsInUse, useRooms } from '../../rooms/read-model';
import { useDayText } from '../dayText';
import { RoomsUnreadable } from './RoomsUnreadable';
import { nightsOf } from './stayDays';
import { CHOOSE, useStay } from './useStay';

export function Summary() {
  const { t } = useTranslation();
  const { hotelId } = useHotel();
  const { stay, today, roomId, onSummary, chooseAnother } = useStay();
  const dayText = useDayText(today);
  const rooms = useRooms(hotelId);
  const room = rooms.data && roomsInUse(rooms.data).find((one) => one.roomId === roomId);

  // Days that can no longer be reserved, a room of another hotel or one that is out of use: back to the first step
  // with the same address.
  if (onSummary && (stay.unusable || (rooms.data && !room))) {
    return <Navigate replace resetScroll={false} search to={CHOOSE} />;
  }
  // A step that is being left shows no other days than the chosen ones.
  if (stay.unusable) {
    return null;
  }

  const facts: readonly (readonly [string, string])[] = [
    [t('reservations.arrival'), dayText.long(stay.arrival)],
    [t('reservations.departure'), dayText.long(stay.departure)],
    [t('reservations.nightsLabel'), String(nightsOf(stay))],
    ...(room
      ? [[t('reservations.roomFor'), t('reservations.peopleCount', { count: room.capacity })] as const]
      : []),
  ];

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[
            // Cannot be used until a reservation can be made.
            { id: 'reserve', label: t('reservations.reserve'), disabled: true, onPress: () => undefined },
            { id: 'other', label: t('reservations.chooseAnother'), variant: 'secondary', onPress: chooseAnother },
          ]}
        />
      }
    >
      {room ? (
        // A column that may shrink, so that a long name without spaces breaks.
        <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
          <Typography as="h3" className="m-0 break-words text-content-primary" variant="title-lg">
            {room.name}
          </Typography>
          <DescriptionList>
            {facts.map(([term, detail]) => (
              <DescriptionList.Item key={term}>
                <DescriptionList.Term>{term}</DescriptionList.Term>
                <DescriptionList.Detail emphasis="primary">{detail}</DescriptionList.Detail>
              </DescriptionList.Item>
            ))}
          </DescriptionList>
          <InlineNote>{t('reservations.notReserved')}</InlineNote>
        </div>
      ) : rooms.isError ? (
        <RoomsUnreadable forbidden={isForbidden(rooms.error)} onRetry={() => void rooms.refetch()} />
      ) : (
        <Skeleton className="h-24" />
      )}
    </PanelBody>
  );
}
