import { DescriptionList, InlineNote, Skeleton, Typography } from '@nevo/ui';
import { Navigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { isForbidden, roomsInUse, useRooms } from '../../rooms/read-model';
import { useDayText } from './dayText';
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

  // A room of another hotel, or one that is out of use: the same days and people, the rooms of this hotel.
  if (onSummary && rooms.data && !room) {
    return <Navigate replace resetScroll={false} search to={CHOOSE} />;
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
        <div className="grid gap-4">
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
