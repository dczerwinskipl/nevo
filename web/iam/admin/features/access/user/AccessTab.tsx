import { InlineNote } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { LoadError } from '../../../shared/page/LoadError';
import { LoadingRows } from '../../../shared/page/LoadingRows';
import { Act, Sections } from '../../../shared/page/Section';
import { may } from '../../../shared/rights';
import { useMissing } from '../../../shared/useMissing';
import { useCatalogNames } from '../../roles';
import type { User } from '../../users';
import { AccessActionDialog } from '../change/AccessActionDialog';
import type { AskedAccess } from '../change/AccessMenu';
import { useAccess } from '../data';
import { AssignRoleDialog } from '../give/AssignRoleDialog';
import { GrantPermissionDialog } from '../give/GrantPermissionDialog';
import { givenPermission, givenRole } from '../given';
import { mergeHeld } from '../held';
import { EffectiveSummary } from './EffectiveSummary';
import { GivenSection } from './GivenSection';

/** What was given to the user: here it is changed. Everything it adds up to is on `EffectivePage`. */
export function AccessTab({ user }: { user: User }) {
  const { t } = useTranslation();
  const access = useAccess(user.id);
  const names = useCatalogNames();
  const [dialog, setDialog] = useState<{ action: 'assign' | 'grant' } | AskedAccess>();
  const missing = useMissing()('missing.here', 'access', 'roles', 'permissions');
  if (missing) {
    return <InlineNote>{missing}</InlineNote>;
  }
  const error = access.error ?? names.error;
  if (error) {
    return <LoadError error={error} onRetry={access.refetch} />;
  }
  if (!access.data || names.pending) {
    return <LoadingRows rows={3} />;
  }
  const { assignments, effectiveGrants, grants } = access.data;
  const roles = mergeHeld(
    assignments,
    ({ roleId }) => roleId,
    ({ assignmentId }) => assignmentId,
  );
  const permissions = mergeHeld(
    grants,
    ({ permission }) => permission,
    ({ grantId }) => grantId,
  );
  const changes = may('manageAccess');
  const close = () => setDialog(undefined);

  return (
    <Sections>
      <GivenSection
        action={
          <Act leadingIcon="plus" onClick={() => setDialog({ action: 'assign' })}>
            {t('assignRole.title')}
          </Act>
        }
        changes={changes}
        empty={t('noRoles')}
        items={roles.map((held) => givenRole(held, names.role(held.id)))}
        title={t('roles')}
        onAsk={setDialog}
      />
      <GivenSection
        action={
          <Act
            aria-label={t('grant.title')}
            leadingIcon="plus"
            onClick={() => setDialog({ action: 'grant' })}
          >
            {t('grant.submit')}
          </Act>
        }
        changes={changes}
        empty={t('noGrants')}
        items={permissions.map((held) => givenPermission(held, names.permission(held.id)))}
        title={t('directPermissions')}
        onAsk={setDialog}
      />
      <EffectiveSummary permissions={effectiveGrants.map(({ permission }) => permission)} userId={user.id} />
      {dialog?.action === 'assign' ? <AssignRoleDialog user={user} onClose={close} /> : null}
      {dialog?.action === 'grant' ? <GrantPermissionDialog user={user} onClose={close} /> : null}
      {dialog && 'access' in dialog ? <AccessActionDialog {...dialog} user={user} onClose={close} /> : null}
    </Sections>
  );
}
