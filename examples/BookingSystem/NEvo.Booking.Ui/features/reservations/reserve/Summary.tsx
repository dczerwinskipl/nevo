import { Alert, DescriptionList, InlineNote, Skeleton, Typography } from '@nevo/ui';
import { Navigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { isForbidden } from '../../../shared/api/answer';
import { useFailureHotel, useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { Translated } from '../../../shared/panel/failures';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RightsOrRecovery } from '../../../shared/step/RightsOrRecovery';
import { stepStore } from '../../../shared/step/steps';
import { useRecovery } from '../../../shared/step/useRecovery';
import { roomsInUse, useRooms } from '../../rooms/read-model';
import { useDayText } from '../dayText';
import { getReservation, useAfterReservationChange } from '../read-model';
import { StaySubject } from '../StaySubject';
import { reserveOperation } from './operations';
import { RoomsUnreadable } from './RoomsUnreadable';
import { nightsOf } from './stayDays';
import { useReserveRoom } from './useReserveRoom';
import { CHOOSE, useStay } from './useStay';

export function Summary() {
  const { t } = useTranslation();
  const { hotelId, may, readRightsAgain } = useHotel();
  const failureHotel = useFailureHotel();
  const { stay, today, roomId, onSummary, chooseAnother } = useStay();
  const dayText = useDayText(today);
  const rooms = useRooms(hotelId);
  const { status, reserve, open, report } = useReserveRoom();
  const { readLists } = useAfterReservationChange();
  const forbidden = status === 'forbidden';
  const rightsUnknown =
    may('reservations.manage') === undefined ||
    may('rooms.read') === undefined ||
    may('availability.read') === undefined;
  const room = rooms.data && roomsInUse(rooms.data).find((one) => one.roomId === roomId);

  const recovery = useRecovery(
    [
      {
        operation: reserveOperation,
        action: t('reservations.reserve'),
        told: status === 'busy' || status === 'failed',
        done: () => t('reservations.waitingDone'),
        read: async ({ hotelId: of, reservationId }: { hotelId: string; reservationId: string }) => {
          void readLists(of);

          return getReservation(reservationId).then(
            (made) => made.version,
            () => undefined,
          );
        },
        settled: ({ reservationId }: { reservationId: string }, outcome) => {
          if (outcome === 'changed') {
            // Said where the user is taken (N4, K7).
            stepStore().say(`reservation:${reservationId}/details`, {
              action: t('reservations.reserve'),
              kind: 'changed',
            });
          }
          open(reservationId, room?.name ?? '');
        },
        failed: (answer) => answer.kind !== 'done' && report(answer, room?.name ?? ''),
        lost: ({ hotelId: of, start, end }: { hotelId: string; start: string; end: string }) => ({
          title: <Translated id="reservation.reserveFailed" values={{ room: room?.name ?? '' }} />,
          subject: <StaySubject end={end} room={room?.name ?? null} start={start} />,
          hotel: failureHotel(of),
        }),
      },
    ],
    'new-reservation/summary',
  );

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
          busy={status === 'busy' ? 'reserve' : recovery.running ? 'recovery' : undefined}
          message={
            forbidden || status === 'failed'
              ? {
                  action: 'reserve',
                  content: (
                    <Alert
                      className="break-words"
                      role="alert"
                      title={
                        forbidden ? t('noLongerAllowed.title') : t('reservation.reserveFailed', { room: room?.name })
                      }
                      tone="danger"
                    >
                      {t(forbidden ? 'noLongerAllowed.hint' : 'reservation.reserveSafe')}
                    </Alert>
                  ),
                }
              : undefined
          }
          actions={[
            {
              id: 'reserve',
              label: t('reservations.reserve'),
              busyLabel: t('reservation.reserving'),
              disabled: !room || !onSummary || rightsUnknown,
              onPress: () => room && void reserve(room, stay),
            },
            { id: 'other', label: t('reservations.chooseAnother'), variant: 'secondary', onPress: chooseAnother },
          ]}
        />
      }
    >
      {room ? (
        // A column that may shrink, so that a long name without spaces breaks.
        <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
          <RightsOrRecovery
            failedTitle={t('reservations.failed')}
            recovery={recovery}
            retryRights={readRightsAgain}
            rightsUnknown={rightsUnknown}
          />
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
