import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { Choice } from '../../../shared/form/Choice';
import { useUsers } from '../../users/read-model';
import { useAccessOf } from '../read-model';
import { ScopeValues } from './ScopeValues';
import { usedValuesOf } from './usedValues';
import type { ScopeDraft } from './useScopeDraft';

export function ScopeFields({ draft: { dimensions, limit, limits } }: { draft: ScopeDraft }) {
  const { t } = useTranslation();
  const format = useFormat();
  const { users } = useUsers();
  const { access } = useAccessOf(users.map(({ id }) => id));
  const used = usedValuesOf(access.values());

  return dimensions.map((id) => {
    const values = limits[id];

    return (
      <div className="grid gap-3" key={id}>
        <Choice
          label={format.dimension(id)}
          options={[
            ['all', t('scope.all')],
            ['some', t('scope.some')],
          ]}
          value={values === undefined ? 'all' : 'some'}
          onChange={(value) => limit(id, value === 'all' ? undefined : [])}
        />
        {values === undefined ? null : (
          <ScopeValues
            known={used.get(id) ?? []}
            label={format.dimension(id)}
            values={values}
            onChange={(next) => limit(id, next)}
          />
        )}
      </div>
    );
  });
}
