import { InlineNote } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { LoadError } from '../../../shared/page/LoadError';
import { LoadingRows } from '../../../shared/page/LoadingRows';
import { Act, Sections } from '../../../shared/page/Section';
import { may } from '../../../shared/rights';
import { useMissing } from '../../../shared/useMissing';
import { useCatalog } from '../../roles/read-model';
import type { User } from '../../users/read-model';
import { AccessActionDialog } from '../change/AccessActionDialog';
import type { AskedAccess } from '../change/AccessMenu';
import { AssignRoleDialog } from '../give/AssignRoleDialog';
import { GrantPermissionDialog } from '../give/GrantPermissionDialog';
import { givenPermission, givenRole } from '../given';
import { heldRoles, mergeHeld, useAccess } from '../read-model';
import { EffectiveSummary } from './EffectiveSummary';
import { GivenSection } from './GivenSection';

/** What was given to the user: here it is changed. Everything it adds up to is on `EffectivePage`. */
export function AccessTab({ user }: { user: User }) {
  const { t } = useTranslation();
  const format = useFormat();
  const access = useAccess(user.id);
  const catalog = useCatalog();
  const [dialog, setDialog] = useState<{ action: 'assign' | 'grant' } | AskedAccess>();
  const missing = useMissing()('missing.here', 'access', 'roles', 'permissions');
  if (missing) {
    return <InlineNote>{missing}</InlineNote>;
  }
  const error = access.error ?? catalog.error;
  if (error) {
    return <LoadError error={error} onRetry={access.refetch} />;
  }
  if (!access.data || catalog.pending) {
    return <LoadingRows rows={3} />;
  }
  const { assignments, effectiveGrants, grants } = access.data;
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
        items={heldRoles(assignments).map((held) =>
          givenRole(held, format.role(catalog.role(held.id) ?? held.id)),
        )}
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
        items={permissions.map((held) =>
          givenPermission(held, format.permission(catalog.permission(held.id) ?? held.id)),
        )}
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
