import { Button, ComboboxItem, cn, MultiSelect, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { AppTile } from '../../shared/Avatar';
import { ActionError } from '../../shared/FormDialog';
import { useFormat } from '../../shared/format';
import { useNotify } from '../../shared/notify';
import { useMissing } from '../../shared/useMissing';
import { usePickerLabels } from '../../shared/usePickerLabels';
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
  const labels = usePickerLabels();
  const fixed = role.isSystem || missing !== undefined;
  const save = useMutation({
    mutationFn: () => changeRole(role.roleId, [...allowed]),
    onSuccess: async () => {
      notify(t('done.changeRole', { name: format.role(role) }));
      await queries.invalidateQueries();
    },
  });
  const changed = allowed.size !== role.permissions.length || role.permissions.some((id) => !allowed.has(id));
  const { supportsSplit } = useWorkspaceCapabilities();

  return (
    <div className={cn('grid grid-cols-1 gap-2', changed && !supportsSplit && 'pb-16')}>
      {fixed ? (
        <Typography className="pb-4 text-content-secondary" variant="body-sm">
          {role.isSystem ? t('systemRole') : missing}
        </Typography>
      ) : null}
      <div className="divide-y divide-border-subtle">
        {byApplication(permissions.data ?? []).map(([application, items]) => {
          const ids = items.map(({ permission }) => permission);
          const chosen = [...allowed].filter((id) => ids.includes(id));

          return (
            <section
              className="grid grid-cols-1 items-start gap-x-6 gap-y-3 py-5 first:pt-1 @min-[44rem]/page:grid-cols-[16rem_minmax(0,1fr)]"
              key={application}
            >
              <div className="flex min-w-0 items-center gap-3">
                <AppTile name={application} />
                <Typography as="h2" className="min-w-0 flex-1" variant="title-sm">
                  {application}
                </Typography>
                <Typography as="span" className="text-content-secondary tabular-nums" variant="body-sm">
                  {t('ofAll', { all: ids.length, some: chosen.length })}
                </Typography>
              </div>
              {fixed ? (
                <Typography
                  as="div"
                  className="grid gap-1 text-content-secondary @min-[44rem]/page:pt-2"
                  variant="body-sm"
                >
                  {chosen.length
                    ? items
                        .filter(({ permission }) => allowed.has(permission))
                        .map((item) => (
                          <span className="text-content-primary" key={item.permission}>
                            {format.permission(item)}
                          </span>
                        ))
                    : t('noneAllowed')}
                </Typography>
              ) : (
                <MultiSelect
                  addPlaceholder={chosen.length < ids.length ? t('picker.add') : undefined}
                  aria-label={t('permissionsOf', { name: application })}
                  disabled={save.isPending}
                  labels={labels}
                  placeholder={t('choosePermissions')}
                  value={chosen}
                  onValueChange={(next) => {
                    notify();
                    onChange(new Set([...[...allowed].filter((id) => !ids.includes(id)), ...next]));
                  }}
                >
                  {items.map((item) => (
                    <ComboboxItem key={item.permission} value={item.permission}>
                      {format.permission(item)}
                    </ComboboxItem>
                  ))}
                </MultiSelect>
              )}
            </section>
          );
        })}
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
