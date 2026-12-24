import { Field, TextInput } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../../shared/Choice';
import type { Scope } from '../../../shared/api/scope';
import { useFormat } from '../../../shared/format';
import { usePermissions, useRoles } from '../../roles/data';

const split = (text: string) =>
  text
    .split(',')
    .map((part) => part.trim())
    .filter(Boolean);

/** Where the access applies. The dimensions come from the permissions, so an application brings its own. */
export function useScope(dimensions: readonly string[], initial?: Scope) {
  const { t } = useTranslation();
  const format = useFormat();
  const [limits, setLimits] = useState<Record<string, string | undefined>>(() =>
    Object.fromEntries(
      Object.entries(initial?.dimensions ?? {}).map(([id, { unrestricted, values }]) => [
        id,
        unrestricted ? undefined : (values ?? []).join(', '),
      ]),
    ),
  );
  const scope: Scope = {
    dimensions: Object.fromEntries(
      dimensions.map((id) => [
        id,
        limits[id] === undefined
          ? { values: null, unrestricted: true }
          : { values: split(limits[id]), unrestricted: false },
      ]),
    ),
  };
  const fields = dimensions.map((id) => {
    const text = limits[id];

    return (
      <div className="grid gap-3" key={id}>
        <Choice
          label={format.dimension(id)}
          options={[
            ['all', t('scope.all')],
            ['some', t('scope.some')],
          ]}
          value={text === undefined ? 'all' : 'some'}
          onChange={(value) => setLimits({ ...limits, [id]: value === 'all' ? undefined : '' })}
        />
        {text === undefined ? null : (
          <Field>
            <TextInput
              aria-label={format.dimension(id)}
              autoFocus
              placeholder={t('scope.placeholder')}
              value={text}
              onChange={(event) => setLimits({ ...limits, [id]: event.target.value })}
            />
            <Field.Description>{t('scope.hint')}</Field.Description>
          </Field>
        )}
      </div>
    );
  });
  const ready = dimensions.every((id) => limits[id] === undefined || split(limits[id]).length > 0);

  return { fields, ready, scope };
}

/** The dimensions of everything a role allows. */
export function useRoleDimensions(roleId: string): string[] {
  const roles = useRoles();
  const permissions = usePermissions();
  const allowed = roles.data?.find((role) => role.roleId === roleId)?.permissions ?? [];

  return [
    ...new Set(
      (permissions.data ?? [])
        .filter(({ permission }) => allowed.includes(permission))
        .flatMap(({ dimensions }) => dimensions),
    ),
  ];
}

export function useRoleOptions() {
  const format = useFormat();
  const roles = useRoles();

  return (roles.data ?? [])
    .map((role) => [role.roleId, format.role(role)] as const)
    .sort((a, b) => a[1].localeCompare(b[1]));
}
