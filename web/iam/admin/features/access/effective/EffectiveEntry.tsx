import { Icon, type IconGlyph, Typography } from '@nevo/ui';
import { KeySquare, Shield } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { useCatalog } from '../../roles/read-model';
import type { EffectivePermission } from './effective';

/** One permission: where it applies and what gives it. */
export function EffectiveEntry({ item: { id, scope, sources } }: { item: EffectivePermission }) {
  const { t } = useTranslation();
  const format = useFormat();
  const catalog = useCatalog();

  return (
    <li className="grid min-w-0 grid-cols-1 gap-x-6 gap-y-1.5 @min-[44rem]/page:grid-cols-2">
      <div className="grid min-w-0 content-start gap-0.5">
        <Typography as="h3" variant="body-md">
          {format.permission(catalog.permission(id) ?? id)}
        </Typography>
        <Typography as="div" className="text-content-secondary" variant="body-sm">
          {format.scope(scope).map((part) => (
            <div key={part.name}>{`${part.name}: ${part.values}`}</div>
          ))}
        </Typography>
      </div>
      <ul className="m-0 grid min-w-0 list-none content-start gap-1.5 p-0 @min-[44rem]/page:pt-px">
        {sources.map((source) => (
          <Source
            icon={source.roleId ? Shield : KeySquare}
            key={source.key}
            name={source.roleId ? format.role(catalog.role(source.roleId) ?? source.roleId) : t('direct')}
            // One source gives all of it, so its scope is the one on the left.
            scope={
              sources.length > 1
                ? format
                    .scope(source.scope)
                    .map(({ values }) => values)
                    .join('; ')
                : ''
            }
          />
        ))}
      </ul>
    </li>
  );
}

const Source = ({ icon, name, scope }: { icon: IconGlyph; name: string; scope: string }) => (
  <Typography as="li" className="flex min-w-0 items-start gap-2 text-content-secondary" variant="body-sm">
    <span className="flex h-[1lh] shrink-0 items-center">
      <Icon name={icon} size="sm" />
    </span>
    <span className="min-w-0">
      <span className="text-content-primary">{name}</span>
      {scope ? `, ${scope}` : null}
    </span>
  </Typography>
);
