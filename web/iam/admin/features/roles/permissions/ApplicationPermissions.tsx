import { ComboboxItem, MultiSelect, Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { AppTile } from '../../../shared/Avatar';
import { useFormat } from '../../../shared/format';
import { usePickerLabels } from '../../../shared/form/usePickerLabels';
import type { Permission } from '../read-model';

/** What the role allows in one application: a field, or only the names when it cannot be changed. */
export function ApplicationPermissions({
  allowed,
  application,
  disabled,
  fixed,
  items,
  onChange,
}: {
  allowed: ReadonlySet<string>;
  application: string;
  disabled: boolean;
  fixed: boolean;
  /** All permissions of the application. */
  items: Permission[];
  onChange: (chosen: string[]) => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const labels = usePickerLabels();
  // In the order they were chosen in.
  const chosen = [...allowed].filter((id) => items.some(({ permission }) => permission === id));

  return (
    <section className="grid grid-cols-1 items-start gap-x-6 gap-y-3 py-5 first:pt-1 @min-[44rem]/page:grid-cols-[16rem_minmax(0,1fr)]">
      <div className="flex min-w-0 items-center gap-3">
        <AppTile name={application} />
        <Typography as="h2" className="min-w-0 flex-1" variant="title-sm">
          {application}
        </Typography>
        <Typography as="span" className="text-content-secondary tabular-nums" variant="body-sm">
          {t('ofAll', { all: items.length, some: chosen.length })}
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
          aria-label={t('permissionsOf', { name: application })}
          disabled={disabled}
          labels={labels}
          placeholder={chosen.length < items.length ? t('choosePermissions') : undefined}
          value={chosen}
          onValueChange={onChange}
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
}
