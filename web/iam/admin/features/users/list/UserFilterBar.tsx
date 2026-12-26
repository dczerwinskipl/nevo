import { useTranslation } from 'react-i18next';

import { FilterSelect } from '../../../shared/form/FilterSelect';
import { SearchField } from '../../../shared/form/SearchField';
import { may } from '../../../shared/rights';
import type { User } from '../read-model';
import { statusFilters, type UserFilters, withStatus } from './filters';

/** Who has no password is known from the events only. */
const usableStatuses = () =>
  statusFilters.filter((key) => may('events') || (key !== 'invited' && key !== 'reset'));

export function UserFilterBar({
  onChange,
  users,
  value: { query, status },
}: {
  onChange: (next: Partial<UserFilters>) => void;
  /** All of them: a status says how many it would show. */
  users: User[];
  value: UserFilters;
}) {
  const { t } = useTranslation();

  return (
    <div className="flex flex-col gap-3 @min-[48rem]/page:flex-row @min-[48rem]/page:items-center">
      <div className="w-full @min-[48rem]/page:max-w-90">
        <SearchField
          label={t('search.label')}
          placeholder={t('search.placeholder')}
          value={query}
          onChange={(next) => onChange({ query: next })}
        />
      </div>
      <div className="@min-[48rem]/page:w-48">
        <FilterSelect
          label={t('filter.label')}
          options={usableStatuses().map((key) => [
            key,
            `${t(`filter.${key}`)} (${withStatus(users, key).length})`,
          ])}
          value={status}
          onChange={(next) => onChange({ status: next })}
        />
      </div>
    </div>
  );
}
