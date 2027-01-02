import { Button, EmptyState } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { mayReserve } from '../../../shared/rights';
import type { ReservationView } from '../read-model';

/** Why a view has no row: the filters, a hotel without rooms, or simply nothing. */
export function NothingToShow({
  view,
  filtered,
  noRoomInUse,
  onClear,
  onAdd,
}: {
  view: ReservationView;
  filtered: boolean;
  noRoomInUse: boolean;
  onClear: () => void;
  onAdd: () => void;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { may } = useHotel();

  if (filtered) {
    return (
      <EmptyState
        actions={
          <Button onClick={onClear} variant="secondary">
            {t('reservations.clearFilters')}
          </Button>
        }
        description={t(view === 'Past' ? 'reservations.changeFilters' : 'reservations.changeFiltersOrPast')}
        title={t('reservations.nothingFits')}
        variant="pane"
      />
    );
  }
  if (view !== 'Current') {
    return (
      <EmptyState
        title={t(view === 'Waiting' ? 'reservations.nothingWaiting' : 'reservations.nothingPast')}
        variant="inline"
      />
    );
  }
  if (noRoomInUse) {
    return (
      <EmptyState
        actions={
          may('rooms.manage') && may('rooms.read') ? (
            <Button onClick={() => void navigate({ to: '/rooms' })} variant="secondary">
              {t('reservations.goToRooms')}
            </Button>
          ) : undefined
        }
        title={t('reservations.noRooms')}
        variant="pane"
      />
    );
  }

  return (
    <EmptyState
      actions={mayReserve(may) ? <Button onClick={onAdd}>{t('reservations.add')}</Button> : undefined}
      description={mayReserve(may) ? t('reservations.startWith') : undefined}
      title={t('reservations.noCurrent')}
      variant="pane"
    />
  );
}
