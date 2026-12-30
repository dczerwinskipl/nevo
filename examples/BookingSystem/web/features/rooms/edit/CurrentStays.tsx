import { InformationList, InlineNote, Skeleton, Typography } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { PanelRow } from '../../../shared/panel/PanelRow';
import type { Reservation } from '../../reservations/read-model';

export function CurrentStays({ rows, loading = false }: { rows?: readonly Reservation[]; loading?: boolean }) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const dates = new Intl.DateTimeFormat(i18n.language === 'pl' ? 'pl' : 'en-GB', {
    day: 'numeric',
    month: 'long',
    timeZone: 'UTC',
  });

  return (
    <section className="grid gap-2">
      <Typography as="h3" variant="title-md" className="m-0">
        {t('rooms.current')} <span className="text-content-secondary">{rows?.length}</span>
      </Typography>
      {loading ? (
        <Skeleton className="h-12" />
      ) : !rows ? (
        <InlineNote>{t('rooms.unknown')}</InlineNote>
      ) : !rows.length ? (
        <InlineNote>{t('rooms.none')}</InlineNote>
      ) : (
        <InformationList className="-mx-2">
          {rows.map(({ reservationId, start, end, status, proposal }) => {
            const count = (Date.parse(end) - Date.parse(start)) / 86400000;
            const period = dates.formatRange(new Date(start), new Date(end));
            return (
              <PanelRow
                key={reservationId}
                id={reservationId}
                name={period + ', ' + t('reservations.nights', { count })}
                details={
                  proposal ? t('reservation.newDates') : status === 'Pending' ? t('reservation.unconfirmed') : undefined
                }
                // Document navigation avoids a phone split-panel close during a cross-place panel transition.
                onOpen={() =>
                  void navigate({ to: '/reservations/$reservationId', params: { reservationId }, reloadDocument: true })
                }
                selected={false}
              />
            );
          })}
        </InformationList>
      )}
    </section>
  );
}
