import { Icon, cn, type IconGlyph } from '@nevo/ui';
import { ChartColumn, Files, Receipt, Server, ShieldCheck } from 'lucide-react';

import { t } from './text';

export const invoices = t('Faktury', 'Invoices');
export const documents = t('Dokumenty', 'Documents');
export const reports = t('Raporty', 'Reports');

const tiles: Record<string, [icon: IconGlyph, tint: string]> = {
  [invoices]: [Receipt, 'avatar-blue'],
  [documents]: [Files, 'avatar-teal'],
  [reports]: [ChartColumn, 'avatar-indigo'],
  'nevo Identity': [ShieldCheck, 'avatar-blue'],
};

/** People are round, applications square. */
export function AppTile({ name, size = 'sm' }: { name: string; size?: 'sm' | 'lg' }) {
  const [icon, tint] = tiles[name] ?? [Server, 'avatar-teal'];

  return (
    <span
      className={cn(
        'flex shrink-0 items-center justify-center rounded-control',
        tint,
        size === 'lg' ? 'size-12' : 'size-9',
      )}
    >
      <Icon className={cn(size === 'lg' && 'size-6')} name={icon} size="md" />
    </span>
  );
}
