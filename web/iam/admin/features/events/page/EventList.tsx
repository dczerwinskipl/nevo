import { Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { LoadingRows } from '../../../shared/page/LoadingRows';
import { useFilters } from '../../../shared/page/useFilters';
import { EventDays } from './EventDays';
import { EventFilterBar } from './EventFilterBar';
import { initialFilters, PAGE } from './filters';
import { useHappenings } from './useHappenings';

/** All events, or those of one user. */
export function EventList({ user }: { user?: string }) {
  const { t } = useTranslation();
  const { change, value } = useFilters(initialFilters);
  const { days, more, pending } = useHappenings(value, user);

  return pending ? (
    <LoadingRows rows={8} />
  ) : (
    <div className="grid grid-cols-1 gap-5">
      <EventFilterBar search={!user} value={value} onChange={change} />
      <EventDays days={days} subjects={!user} />
      {more ? (
        <Button
          className="justify-self-center"
          variant="secondary"
          onClick={() => change({ limit: value.limit + PAGE })}
        >
          {t('showMore')}
        </Button>
      ) : null}
    </div>
  );
}
