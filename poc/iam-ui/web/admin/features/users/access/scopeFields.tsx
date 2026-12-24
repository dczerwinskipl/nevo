import { ComboboxItem, Field, MultiSelect } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { Choice } from '../../../shared/Choice';
import type { Scope } from '../../../shared/api/scope';
import { useFormat } from '../../../shared/format';
import { usePickerLabels } from '../../../shared/usePickerLabels';
import { usePermissions, useRoles } from '../../roles/data';
import { useScopeValues } from './data';

/** Where the access applies. The dimensions come from the permissions, so an application brings its own. */
export function useScope(dimensions: readonly string[], initial?: Scope) {
  const { t } = useTranslation();
  const format = useFormat();
  const used = useScopeValues();
  /** Undefined is no limit. */
  const [limits, setLimits] = useState<Record<string, string[] | undefined>>(() =>
    Object.fromEntries(
      Object.entries(initial?.dimensions ?? {}).map(([id, { unrestricted, values }]) => [
        id,
        unrestricted ? undefined : (values ?? []),
      ]),
    ),
  );
  const scope: Scope = {
    dimensions: Object.fromEntries(
      dimensions.map((id) => [id, { values: limits[id] ?? null, unrestricted: limits[id] === undefined }]),
    ),
  };
  const fields = dimensions.map((id) => {
    const values = limits[id];

    return (
      <div className="grid gap-3" key={id}>
        <Choice
          label={format.dimension(id)}
          options={[
            ['all', t('scope.all')],
            ['some', t('scope.some')],
          ]}
          value={values === undefined ? 'all' : 'some'}
          onChange={(value) => setLimits({ ...limits, [id]: value === 'all' ? undefined : [] })}
        />
        {values === undefined ? null : (
          <ScopeValues
            known={used.get(id) ?? []}
            label={format.dimension(id)}
            values={values}
            onChange={(next) => setLimits({ ...limits, [id]: next })}
          />
        )}
      </div>
    );
  });
  const ready = dimensions.every((id) => limits[id] === undefined || limits[id].length > 0);

  return { fields, ready, scope };
}

/** IAM has no list of companies, so the values already in use are suggested and a new one can be typed. */
function ScopeValues({
  known,
  label,
  onChange,
  values,
}: {
  known: string[];
  label: string;
  onChange: (values: string[]) => void;
  values: string[];
}) {
  const { t } = useTranslation();
  const labels = usePickerLabels();
  const [typed, setTyped] = useState('');
  const text = typed.trim();
  const options = [...new Set([...known, ...values])];
  const unknown = known.length ? values.filter((value) => !known.includes(value)) : [];

  return (
    <Field>
      <MultiSelect
        addPlaceholder={t('picker.add')}
        aria-label={label}
        labels={labels}
        placeholder={t('scope.placeholder')}
        value={values}
        onInputChange={setTyped}
        onValueChange={onChange}
      >
        {options.map((value) => (
          <ComboboxItem key={value} value={value}>
            {value}
          </ComboboxItem>
        ))}
        {text && !options.includes(text) ? (
          <ComboboxItem key={text} textValue={text} value={text}>
            {t('scope.new', { value: text })}
          </ComboboxItem>
        ) : null}
      </MultiSelect>
      {unknown.length ? (
        <Field.Description>{t('scope.unknown', { values: unknown.join(', ') })}</Field.Description>
      ) : null}
    </Field>
  );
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
