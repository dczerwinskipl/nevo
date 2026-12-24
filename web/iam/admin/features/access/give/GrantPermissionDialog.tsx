import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { applicationOf } from '../../../made-up';
import { useFormat } from '../../../shared/format';
import { Choice } from '../../../shared/form/Choice';
import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import { usePermissions } from '../../roles/read-model';
import type { User } from '../../users/read-model';
import { grantPermission } from '../api';
import { ScopeFields } from '../scope/ScopeFields';
import { useScopeDraft } from '../scope/useScopeDraft';

export function GrantPermissionDialog({ onClose, user }: { onClose: () => void; user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const permissions = usePermissions();
  const [id, setId] = useState('');
  const chosen = permissions.data?.find(({ permission }) => permission === id);
  const scope = useScopeDraft(chosen?.dimensions ?? []);

  return (
    <FormDialog
      description={t('grant.description', { name: user.name })}
      ready={scope.ready && Boolean(chosen)}
      submit={() => grantPermission(user.id, id, scope.scope)}
      submitLabel={t('grant.submit')}
      title={t('grant.title')}
      onClose={onClose}
      onDone={() => notify(t('done.grant', { name: chosen ? format.permission(chosen) : id }))}
    >
      <Choice
        label={t('permission_one')}
        options={(permissions.data ?? [])
          .filter(({ status }) => status === 'Active')
          .map((permission) => [
            permission.permission,
            `${applicationOf(permission)}: ${format.permission(permission)}`,
          ])}
        placeholder={t('grant.choose')}
        value={id}
        onChange={setId}
      />
      <ScopeFields draft={scope} />
    </FormDialog>
  );
}
