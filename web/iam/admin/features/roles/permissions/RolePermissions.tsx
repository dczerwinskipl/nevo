import { cn, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { ActionError } from '../../../shared/form/ActionError';
import { useNotify } from '../../../shared/notify';
import { useMissing } from '../../../shared/useMissing';
import { useHolders } from '../../access';
import type { Role } from '../api';
import { byApplication } from '../byApplication';
import { usePermissions } from '../data';
import { ApplicationPermissions } from './ApplicationPermissions';
import { SaveBar } from './SaveBar';
import { allowOf } from './roleDraft';
import type { RoleDraft } from './useRoleDraft';
import { useSaveRole } from './useSaveRole';

/** What the role allows and what it does not, application by application. Saving appears with the first change. */
export function RolePermissions({
  draft: { allow, allowed, changed, reset },
  role,
}: {
  draft: RoleDraft;
  role: Role;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const permissions = usePermissions();
  const { holders } = useHolders();
  const missing = useMissing()('missing.change', 'manageRoles');
  const save = useSaveRole();
  const { supportsSplit } = useWorkspaceCapabilities();
  const fixed = role.isSystem || missing !== undefined;

  return (
    <div className={cn('grid grid-cols-1 gap-2', changed && !supportsSplit && 'pb-16')}>
      {fixed ? (
        <Typography className="pb-4 text-content-secondary" variant="body-sm">
          {role.isSystem ? t('systemRole') : missing}
        </Typography>
      ) : null}
      <div className="divide-y divide-border-subtle">
        {byApplication(permissions.data ?? []).map(([application, items]) => (
          <ApplicationPermissions
            allowed={allowed}
            application={application}
            disabled={save.isPending}
            fixed={fixed}
            items={items}
            key={application}
            onChange={(next) => {
              // The message about the last change would lie above the buttons that appear now.
              notify();
              allow(
                allowOf(
                  allowed,
                  items.map(({ permission }) => permission),
                  next,
                ),
              );
            }}
          />
        ))}
      </div>
      <ActionError error={save.error} />
      {changed ? (
        <SaveBar
          affected={holders(role.roleId).length}
          disabled={save.isPending}
          onCancel={reset}
          onSave={() => save.mutate({ allowed, role })}
        />
      ) : null}
    </div>
  );
}
