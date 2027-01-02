import { Alert, Button, EmptyState, Skeleton } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { isForbidden, isNotFound } from '../../../shared/api/answer';
import { useHotel } from '../../../shared/hotel';
import { searchWithout, type PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { useContentHotel } from '../../../shared/panel/useContentHotel';
import { RightsOrRecovery } from '../../../shared/step/RightsOrRecovery';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { ChangeDates } from '../change-dates/ChangeDates';
import { keptDaysOf } from '../change-dates/keptDays';
import { UnsavableDates } from '../change-dates/UnsavableDates';
import { useReservation } from '../read-model';
import { clearHeldNote, type ReservationStepState } from '../reservationStep';
import { ReservationContent } from './ReservationContent';
import { UnreadState } from './UnreadState';
import { useReservationRecovery } from './useReservationRecovery';

/** An unfinished operation of a step whose reservation is not there, or may not be shown as it was. */
function GoneRecovery({ dates }: { dates?: boolean }) {
  const { t } = useTranslation();
  const { may, readRightsAgain } = useHotel();
  const rightsUnknown = may('reservations.read') === undefined || may('reservations.manage') === undefined;
  const recovery = useReservationRecovery({ dates });

  return (
    <RightsOrRecovery
      failedTitle={t('reservations.failed')}
      recovery={recovery}
      retryRights={readRightsAgain}
      rightsUnknown={rightsUnknown}
    />
  );
}

/** The panel of one reservation. Nothing of it is shown before its hotel is the chosen one. */
export function ReservationDetails({ params, dates }: { params: PanelParams; dates?: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { hotelId, may, readRightsAgain } = useHotel();
  const step = useStep();
  const store = useStepStore();
  const { reservation, error, readAt, retry } = useReservation(params.id!, hotelId);
  const hotel = useContentHotel(reservation?.hotelId);
  const stepOutcome = !dates ? (store.outcome(step) as ReservationStepState | undefined) : undefined;
  const arrived = stepOutcome?.arrived;
  // After "Try again" its button says where the focus goes: what is drawn anew does not take it by itself.
  const [retried, setRetried] = useState<typeof arrived>();
  const takesFocus = arrived !== undefined && arrived !== retried;
  const days = dates ? keptDaysOf(store.draft(step)) : undefined;
  const rightsUnknown = may('reservations.read') === undefined || may('reservations.manage') === undefined;
  const lost =
    !rightsUnknown &&
    (isForbidden(error) || may('reservations.read') === false || (days !== undefined && hotel === 'not-here'));
  // What was sent goes with the right to read.
  useEffect(() => {
    if (lost) {
      store.forget(step);
    }
  }, [lost, store, step]);
  // Once the reservation is read, the persisted "held" note is no longer needed.
  useEffect(() => {
    if (!dates && reservation && hotel === 'shown') {
      clearHeldNote(step);
    }
  }, [dates, hotel, reservation, step]);

  const readAgain = () => {
    setRetried(arrived);
    retry();
  };

  if (days && (lost || isNotFound(error))) {
    return (
      <UnsavableDates
        days={days}
        // Nothing can be repeated once the right is gone.
        notice={lost ? null : <GoneRecovery dates />}
        title={t(lost ? 'noLongerAllowed.title' : 'reservation.notHere')}
      />
    );
  }
  if (days && rightsUnknown && (error || hotel === 'not-here')) {
    return (
      <UnsavableDates
        actions={readRightsAgain ? <RetryButton onRetry={readRightsAgain} /> : undefined}
        days={days}
        title={t('reservations.failed')}
      />
    );
  }
  if (rightsUnknown && hotel === 'not-here') {
    return (
      <PanelBody>
        <Alert
          actions={readRightsAgain ? <RetryButton onRetry={readRightsAgain} /> : undefined}
          role="alert"
          title={t('reservations.failed')}
          tone="danger"
        />
      </PanelBody>
    );
  }
  if (isNotFound(error) || (!rightsUnknown && hotel === 'not-here')) {
    return (
      <PanelBody>
        <GoneRecovery dates={dates} />
        <EmptyState
          actions={
            <Button
              onClick={() =>
                void navigate({
                  to: params.list,
                  search: (search: object) => searchWithout(search),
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
  // Just held, and it cannot be read after a reload or a sign-in: what the tab noted still says that it is held (K13).
  if (!dates && !arrived && error && !reservation && !lost && !isForbidden(error) && store.note(step) === 'held') {
    return (
      <PanelBody>
        <UnreadState held onRetry={retry} />
      </PanelBody>
    );
  }
  if (reservation && hotel === 'shown') {
    if (dates) return <ChangeDates key={reservation.reservationId} reservation={reservation} />;
    return (
      <ReservationContent
        key={reservation.reservationId}
        readAt={readAt}
        reservation={reservation}
        takesFocus={takesFocus}
      />
    );
  }

  // A first hold or "Reserve again" is done, although the new reservation cannot be shown: say that, not only that loading failed.
  if (arrived && error && !reservation && !isForbidden(error)) {
    return (
      <PanelBody>
        <UnreadState onRetry={readAgain} room={arrived.room} takesFocus={takesFocus} />
      </PanelBody>
    );
  }

  return (
    <PanelBody>
      {error && !reservation ? (
        <Alert
          actions={<RetryButton onRetry={readAgain} />}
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
