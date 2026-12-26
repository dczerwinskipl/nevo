import { MenuItem, OverflowMenu } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { canChangeScope, type GivenAccess } from '../given';

export interface AskedAccess {
  access: GivenAccess;
  action: 'scope' | 'remove';
}

/** What can be done with a given role or permission. The row it is in belongs to `name`. */
export function AccessMenu({
  access,
  name,
  onAsk,
}: {
  access: GivenAccess;
  name: string;
  onAsk: (asked: AskedAccess) => void;
}) {
  const { t } = useTranslation();

  return (
    <OverflowMenu label={name} size="sm" triggerLabel={t('actionsOf', { name })}>
      {canChangeScope(access) ? (
        <MenuItem onSelect={() => onAsk({ access, action: 'scope' })}>{t('changeScope.title')}</MenuItem>
      ) : null}
      <MenuItem tone="danger" onSelect={() => onAsk({ access, action: 'remove' })}>
        {t(access.kind === 'role' ? 'removeRole' : 'removePermission')}
      </MenuItem>
    </OverflowMenu>
  );
}
