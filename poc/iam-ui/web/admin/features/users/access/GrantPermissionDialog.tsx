import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { applicationOf } from '../../../made-up';
import { Choice } from '../../../shared/Choice';
import { FormDialog } from '../../../shared/FormDialog';
import { useFormat } from '../../../shared/format';
import { useNotify } from '../../../shared/notify';
import { usePermissions } from '../../roles/data';
import type { User } from '../data';
import { grantPermission } from './api';
import { useScope } from './scopeFields';

export function GrantPermissionDialog({ onClose, user }: { onClose: () => void; user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const permissions = usePermissions();
  const [id, setId] = useState('');
  const chosen = permissions.data?.find(({ permission }) => permission === id);
  const { fields, ready, scope } = useScope(chosen?.dimensions ?? []);

  return (
    <FormDialog
      description={t('grant.description', { name: user.name })}
      ready={ready && Boolean(chosen)}
      submit={() => grantPermission(user.id, id, scope)}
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
      {fields}
    </FormDialog>
  );
}
