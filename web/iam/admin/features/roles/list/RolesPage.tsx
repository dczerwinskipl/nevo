import { Shield } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { LoadingRows } from '../../../shared/page/LoadingRows';
import { Page } from '../../../shared/page/Page';
import { may } from '../../../shared/rights';
import { AssignRoleDialog } from '../../access';
import { CreateRoleDialog } from '../create/CreateRoleDialog';
import { usePermissions, useRoles } from '../read-model';
import { type RoleAction, RoleList } from './RoleList';

export function RolesPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const permissions = usePermissions();
  const roles = useRoles();
  const [dialog, setDialog] = useState<{ kind: 'create' } | RoleAction>();
  const error = roles.error ?? permissions.error;
  const close = () => setDialog(undefined);

  return (
    <Page
      error={error}
      header={{
        actions:
          error || !may('manageRoles')
            ? undefined
            : [
                {
                  id: 'create',
                  label: t('createRole.title'),
                  icon: 'plus',
                  primary: true,
                  onPress: () => setDialog({ kind: 'create' }),
                },
              ],
        icon: Shield,
        title: t('roles'),
      }}
      onRetry={() => Promise.all([roles.refetch(), permissions.refetch()])}
    >
      {roles.data && !permissions.isPending ? (
        <RoleList
          roles={roles.data.toSorted((a, b) => format.role(a).localeCompare(format.role(b)))}
          onAction={setDialog}
        />
      ) : (
        <LoadingRows />
      )}
      {dialog?.kind === 'create' ? <CreateRoleDialog onClose={close} /> : null}
      {dialog?.kind === 'copy' ? <CreateRoleDialog from={dialog.role} onClose={close} /> : null}
      {dialog?.kind === 'assign' ? <AssignRoleDialog roleId={dialog.role.roleId} onClose={close} /> : null}
    </Page>
  );
}
