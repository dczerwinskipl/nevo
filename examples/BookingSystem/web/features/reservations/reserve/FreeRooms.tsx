import { useRouterState } from '@tanstack/react-router';
import { InlineNote, Skeleton, Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { RoomRows } from './RoomRows';
import { RoomsUnreadable } from './RoomsUnreadable';
import type { Stay } from './stayDays';
import { useOfferedRooms } from './useOfferedRooms';

function Heading({ title, count }: { title: string; count?: number }) {
  return (
    <Typography as="h3" className="m-0 text-content-primary" variant="title-md">
      {title}
      {count === undefined ? null : (
        <Typography as="span" className="ml-2 text-content-secondary tabular-nums" variant="body-sm">
          {count}
        </Typography>
      )}
    </Typography>
  );
}

function Line({ children }: { children: string }) {
  return (
    <Typography as="p" className="m-0 text-content-secondary" variant="body-md">
      {children}
    </Typography>
  );
}

/** The free rooms of a stay: those large enough, then those too small, or why there are none. */
export function FreeRooms({ stay, onChoose }: { stay: Stay; onChoose: (roomId: string) => void }) {
  const { t } = useTranslation();
  const { hotelId } = useHotel();
  const rooms = useOfferedRooms(hotelId, stay);
  const sameId = useRouterState({ select: (router) => (router.location.search as { sameRoom?: string }).sameRoom });
  const same = rooms.known?.find((room) => room.roomId === sameId);
  const all = rooms.offered;
  const available = all && [...all.fitting, ...all.tooSmall].find((room) => room.roomId === sameId);
  const offered = all && {
    fitting: all.fitting.filter((room) => room !== available),
    tooSmall: all.tooSmall.filter((room) => room !== available),
    total: all.total - Number(!!available),
  };

  if (rooms.failed) {
    return <RoomsUnreadable forbidden={rooms.forbidden} onRetry={rooms.retry} />;
  }
  if (rooms.loading) {
    return (
      <div className="grid gap-2">
        <Heading title={t('reservations.freeRooms')} />
        <Skeleton className="h-11" />
        <Skeleton className="h-11" />
        <Skeleton className="h-11" />
        {rooms.slow ? (
          <div role="status">
            <InlineNote>{t('panel.slow')}</InlineNote>
          </div>
        ) : null}
      </div>
    );
  }
  if (!offered || (!same && !offered.total)) {
    return <Line>{t(rooms.noRoom ? 'reservations.noRooms' : 'reservations.noFreeRooms')}</Line>;
  }

  return (
    <>
      {same && (
        <div className="grid min-w-0 gap-2 break-words">
          <Heading title={t('dates.same')} />
          {available ? (
            <RoomRows rooms={[available]} onChoose={onChoose} />
          ) : (
            <Line>{t('dates.taken', { room: same.name })}</Line>
          )}
        </div>
      )}
      {offered.total ? (
        <div className="grid gap-2">
          <Heading count={offered.total} title={t(same ? 'dates.other' : 'reservations.freeRooms')} />
          {offered.fitting.length ? (
            <RoomRows onChoose={onChoose} rooms={offered.fitting} />
          ) : (
            <Line>{t('reservations.noneLarge', { count: stay.people })}</Line>
          )}
        </div>
      ) : (
        !available && <Line>{t('reservations.noFreeRooms')}</Line>
      )}
      {offered.tooSmall.length ? (
        <div className="grid gap-2">
          <Heading title={t('reservations.tooSmall', { count: stay.people })} />
          <RoomRows onChoose={onChoose} rooms={offered.tooSmall} />
        </div>
      ) : null}
    </>
  );
}
