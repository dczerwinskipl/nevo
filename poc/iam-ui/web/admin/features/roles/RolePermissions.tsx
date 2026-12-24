import { Button, CheckboxField, cn, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { AppTile } from '../../shared/Avatar';
import { ActionError } from '../../shared/FormDialog';
import { useFormat } from '../../shared/format';
import { useNotify } from '../../shared/notify';
import { useMissing } from '../../shared/useMissing';
import { useHolders } from '../users/access/data';
import { changeRole, type Role } from './api';
import { byApplication, usePermissions } from './data';

/** What the role allows and what it does not, application by application. Saving appears with the first change. */
export function RolePermissions({
  allowed,
  onChange,
  role,
}: {
  allowed: Set<string>;
  onChange: (allowed: Set<string>) => void;
  role: Role;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const queries = useQueryClient();
  const permissions = usePermissions();
  const missing = useMissing()('missing.change', 'manageRoles');
  const affected = useHolders().holders(role.roleId).length;
  const save = useMutation({
    mutationFn: () => changeRole(role.roleId, [...allowed]),
    onSuccess: async () => {
      notify(t('done.changeRole', { name: format.role(role) }));
      await queries.invalidateQueries();
    },
  });
  const changed = allowed.size !== role.permissions.length || role.permissions.some((id) => !allowed.has(id));
  const { supportsSplit } = useWorkspaceCapabilities();
  const toggle = (id: string) => {
    notify();
    onChange(new Set(allowed.has(id) ? [...allowed].filter((item) => item !== id) : [...allowed, id]));
  };

  return (
    <div className={cn('grid grid-cols-1 gap-2', changed && !supportsSplit && 'pb-16')}>
      {role.isSystem || missing ? (
        <Typography className="pb-4 text-content-secondary" variant="body-sm">
          {role.isSystem ? t('systemRole') : missing}
        </Typography>
      ) : null}
      <div className="divide-y divide-border-subtle">
        {byApplication(permissions.data ?? []).map(([application, items]) => (
          <section
            className="grid grid-cols-1 gap-x-6 gap-y-3 py-5 first:pt-1 @min-[44rem]/page:grid-cols-[16rem_minmax(0,1fr)]"
            key={application}
          >
            <div className="flex items-start gap-3">
              <AppTile name={application} />
              <div className="grid gap-0.5">
                <Typography as="h2" variant="title-sm">
                  {application}
                </Typography>
                <Typography as="div" className="text-content-secondary" variant="body-sm">
                  {t('ofAll', {
                    all: items.length,
                    some: items.filter(({ permission }) => allowed.has(permission)).length,
                  })}
                </Typography>
              </div>
            </div>
            <div className="ml-12 grid gap-3 @min-[44rem]/page:ml-0">
              {items.map((item) => (
                <CheckboxField
                  checked={allowed.has(item.permission)}
                  className="mt-0"
                  disabled={role.isSystem || missing !== undefined || save.isPending}
                  fieldClassName="items-center"
                  key={item.permission}
                  label={format.permission(item)}
                  onCheckedChange={() => toggle(item.permission)}
                />
              ))}
            </div>
          </section>
        ))}
      </div>
      <ActionError error={save.error} />
      {changed ? (
        <div
          className={cn(
            'bottom-0 flex flex-wrap items-center justify-between gap-3 border-t border-border-subtle bg-surface py-4',
            // The sheet of a phone hides its overflow, so nothing sticks inside it.
            supportsSplit ? 'sticky' : 'fixed inset-x-0 z-10 px-4',
          )}
        >
          <Typography as="div" className="text-content-secondary" variant="body-sm">
            {affected ? t('roleChange', { count: affected }) : null}
          </Typography>
          <div className="flex gap-2">
            <Button
              disabled={save.isPending}
              variant="secondary"
              onClick={() => onChange(new Set(role.permissions))}
            >
              {t('cancel')}
            </Button>
            <Button disabled={save.isPending} onClick={() => save.mutate()}>
              {t('saveChanges')}
            </Button>
          </div>
        </div>
      ) : null}
    </div>
  );
}
