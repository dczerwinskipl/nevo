import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/FormDialog';
import type { Scope } from '../../../shared/api/scope';
import { useNotify } from '../../../shared/notify';
import type { User } from '../data';
import { assignRole, grantPermission } from './api';
import { useScope } from './scopeFields';
import { useRemoveAll } from './useRemoveAll';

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
  const removeOld = useRemoveAll(kind, access.sourceIds);
  // Two steps: when only the old one could not be removed, a second try must not add the new one again.
  const [added, setAdded] = useState(false);
  const { fields, ready, scope } = useScope(Object.keys(access.scope.dimensions), access.scope);

  return (
    <FormDialog
      description={t('changeScope.description', { name, user: user.name })}
      errorTitle={added ? t('changeScope.oldLeft') : undefined}
      ready={ready}
      submit={async () => {
        if (!added) {
          await (kind === 'role' ? assignRole : grantPermission)(user.id, access.id, scope);
          setAdded(true);
        }
        await removeOld();
      }}
      submitLabel={t('save')}
      title={t('changeScope.title')}
      onClose={onClose}
      onDone={() => notify(t('done.changeScope', { name }))}
    >
      {added ? null : fields}
    </FormDialog>
  );
}
