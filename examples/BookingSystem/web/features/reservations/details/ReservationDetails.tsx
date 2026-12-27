import { Alert, Button, EmptyState, Skeleton } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { isForbidden, isNotFound } from '../../../shared/api/refusal';
import { useHotel } from '../../../shared/hotel';
import { searchWithout, type PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useContentHotel } from '../../../shared/panel/useContentHotel';
import { useReservation } from '../read-model';
import { ChangeDates } from '../change-dates/ChangeDates';
import { OldKeptAlert } from './OldKeptAlert';
import { ReservationContent } from './ReservationContent';
import { UnreadState } from './UnreadState';
import { useReservedAgain } from './useArrivalAfterReservingAgain';

/** The panel of one reservation. Nothing of it is shown before its hotel is the chosen one. */
export function ReservationDetails({ params, dates }: { params: PanelParams; dates?: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { hotelId } = useHotel();
  const { reservation, error, readAt, retry } = useReservation(params.id!, hotelId);
  const hotel = useContentHotel(reservation?.hotelId);
  const reservedAgain = useReservedAgain(params.id!);

  if (isNotFound(error) || hotel === 'not-here') {
    return (
      <PanelBody>
        <EmptyState
          actions={
            <Button
              onClick={() =>
                void navigate({
                  to: params.list,
                  search: ((search: object) => searchWithout(search)) as never,
                  resetScroll: false,
                })
              }
              variant="secondary"
            >
              {t('reservation.back')}
            </Button>
          }
          title={t('reservation.notHere')}
          variant="pane"
        />
      </PanelBody>
    );
  }
  if (reservation && hotel === 'shown') {
    if (dates) return <ChangeDates key={reservation.reservationId} reservation={reservation} />;
    return <ReservationContent key={reservation.reservationId} readAt={readAt} reservation={reservation} />;
  }

  // "Reserve again" is done, although the new reservation cannot be shown: that is said, and not only that loading failed.
  if (reservedAgain && error && !reservation && !isForbidden(error)) {
    return (
      <PanelBody>
        <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
          {reservedAgain.oldKept ? <OldKeptAlert /> : null}
          <UnreadState onRetry={retry} room={reservedAgain.room} />
        </div>
      </PanelBody>
    );
  }

  return (
    <PanelBody>
      {error && !reservation ? (
        <Alert
          actions={
            <Button onClick={retry} size="sm" variant="secondary">
              {t('retry')}
            </Button>
          }
          role="alert"
          title={t(isForbidden(error) ? 'noLongerAllowed.title' : 'reservation.loadFailed')}
          tone="danger"
        >
          {t(isForbidden(error) ? 'noLongerAllowed.hint' : 'reservations.checkConnection')}
        </Alert>
      ) : (
        <div className="grid gap-3">
          <Skeleton className="h-8 w-32" />
          <Skeleton className="h-24" />
          <Skeleton className="h-48" />
        </div>
      )}
    </PanelBody>
  );
}
