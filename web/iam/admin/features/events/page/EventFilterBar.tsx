import { cn } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { FilterSelect } from '../../../shared/form/FilterSelect';
import { SearchField } from '../../../shared/form/SearchField';
import { type Kind, kinds } from '../rules';
import { type EventFilters, type Period, periods } from './filters';

export function EventFilterBar({
  onChange,
  search,
  value: { kind, period, query },
}: {
  onChange: (next: Partial<EventFilters>) => void;
  /** The events of one user have nothing to search for. */
  search: boolean;
  value: EventFilters;
}) {
  const { t } = useTranslation();

  return (
    <div
      className={cn(
        'grid grid-cols-1 gap-3 @min-[20rem]/page:grid-cols-2',
        search
          ? '@min-[48rem]/page:grid-cols-[minmax(0,22.5rem)_13rem_10rem]'
          : '@min-[48rem]/page:grid-cols-[13rem_10rem]',
      )}
    >
      {search ? (
        <div className="@min-[20rem]/page:col-span-2 @min-[48rem]/page:col-span-1">
          <SearchField
            label={t('searchEvents')}
            value={query}
            onChange={(next) => onChange({ query: next })}
          />
        </div>
      ) : null}
      <FilterSelect
        label={t('type')}
        options={(Object.keys(kinds) as Kind[]).map((key) => [key, t(`kind.${key}`)])}
        value={kind}
        onChange={(next) => onChange({ kind: next })}
      />
      <FilterSelect
        label={t('periodLabel')}
        options={(Object.keys(periods) as Period[]).map((key) => [key, t(`period.${key}`)])}
        value={period}
        onChange={(next) => onChange({ period: next })}
      />
    </div>
  );
}
