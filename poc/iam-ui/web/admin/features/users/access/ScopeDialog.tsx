import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/FormDialog';
import type { Scope } from '../../../shared/api/scope';
import { useNotify } from '../../../shared/notify';
import type { User } from '../data';
import { assignRole, grantPermission, revokeAssignment, revokeGrant } from './api';
import { useScope } from './scopeFields';

/** Where a role or a permission of a user applies. The API cannot change it, so the new one comes before the old one goes. */
export function ScopeDialog({
  access,
  kind,
  name,
  onClose,
  user,
}: {
  access: { id: string; scope: Scope; sourceIds: string[] };
  kind: 'role' | 'permission';
  name: string;
  onClose: () => void;
  user: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const { fields, ready, scope } = useScope(Object.keys(access.scope.dimensions), access.scope);

  return (
    <FormDialog
      description={t('changeScope.description', { name, user: user.name })}
      ready={ready}
      submit={async () => {
        await (kind === 'role' ? assignRole : grantPermission)(user.id, access.id, scope);
        for (const id of access.sourceIds) {
          await (kind === 'role' ? revokeAssignment : revokeGrant)(id);
        }
      }}
      submitLabel={t('save')}
      title={t('changeScope.title')}
      onClose={onClose}
      onDone={() => notify(t('done.changeScope', { name }))}
    >
      {fields}
    </FormDialog>
  );
}
