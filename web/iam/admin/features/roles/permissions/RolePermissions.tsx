import { cn, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { ActionError } from '../../../shared/form/ActionError';
import { useNotify } from '../../../shared/notify';
import { useMissing } from '../../../shared/useMissing';
import { useHolders } from '../../access/read-model';
import { byApplication, type Role, usePermissions } from '../read-model';
import { ApplicationPermissions } from './ApplicationPermissions';
import { SaveBar } from './SaveBar';
import type { RoleEdit } from './useRoleEdit';

/** What the role allows and what it does not, application by application. Saving appears with the first change. */
export function RolePermissions({ edit, role }: { edit: RoleEdit; role: Role }) {
  const { t } = useTranslation();
  const notify = useNotify();
  const permissions = usePermissions();
  const { error, holders, pending } = useHolders();
  const missing = useMissing()('missing.change', 'manageRoles');
  const { supportsSplit } = useWorkspaceCapabilities();
  const fixed = role.isSystem || missing !== undefined;

  return (
    <div className={cn('grid grid-cols-1 gap-2', edit.changed && !supportsSplit && 'pb-16')}>
      {fixed ? (
        <Typography className="pb-4 text-content-secondary" variant="body-sm">
          {role.isSystem ? t('systemRole') : missing}
        </Typography>
      ) : null}
      <div className="divide-y divide-border-subtle">
        {byApplication(permissions.data ?? []).map(([application, items]) => (
          <ApplicationPermissions
            allowed={edit.allowed}
            application={application}
            disabled={edit.saving}
            fixed={fixed}
            items={items}
            key={application}
            onChange={(next) => {
              // The message about the last change would lie above the buttons that appear now.
              notify();
              edit.choose(
                items.map(({ permission }) => permission),
                next,
              );
            }}
          />
        ))}
      </div>
      <ActionError error={edit.error} />
      {edit.changed ? (
        <SaveBar
          affected={error || pending ? undefined : holders(role.roleId).length}
          disabled={edit.saving}
          onCancel={edit.cancel}
          onSave={edit.save}
        />
      ) : null}
    </div>
  );
}
