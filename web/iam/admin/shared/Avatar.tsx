import { cn, Icon, type IconGlyph } from '@nevo/ui';
import { AppWindow, ChartColumn, Files, Receipt, ShieldCheck } from 'lucide-react';
import { useTranslation } from 'react-i18next';

const tints = ['avatar-blue', 'avatar-teal', 'avatar-indigo'];

const avatarSizes = {
  xs: 'size-7 text-label-sm',
  sm: 'size-9 text-label-md',
  lg: 'size-16 text-title-lg',
};

export function Avatar({ name, size = 'sm' }: { name: string; size?: keyof typeof avatarSizes }) {
  const [first = '?', second] = name.split(/[ ._@-]+/).filter(Boolean);
  const sum = [...name].reduce((total, letter) => total + letter.charCodeAt(0), 0);

  return (
    <span
      aria-hidden="true"
      className={cn(
        'flex shrink-0 items-center justify-center rounded-full uppercase',
        tints[sum % tints.length],
        avatarSizes[size],
      )}
    >
      {first[0]}
      {second?.[0] ?? first[1]}
    </span>
  );
}

/** Who has it: faces first, the number after them. Without names it is not known who. */
export function Faces({ names }: { names?: string[] }) {
  const { t } = useTranslation();
  if (!names) {
    return '–';
  }

  return (
    <span className="flex items-center gap-2.5">
      {names.length ? (
        <span className="flex gap-1">
          {names.slice(0, 3).map((name) => (
            <Avatar key={name} name={name} size="xs" />
          ))}
        </span>
      ) : null}
      {t('peopleCount', { count: names.length })}
    </span>
  );
}

const tiles: Record<string, [icon: IconGlyph, tint: string]> = {
  Faktury: [Receipt, 'avatar-blue'],
  Dokumenty: [Files, 'avatar-teal'],
  Raporty: [ChartColumn, 'avatar-indigo'],
  'nevo Identity': [ShieldCheck, 'avatar-blue'],
};

/** People are round, applications square. IAM has no icons: the known names have one, the others the icon they are given. */
export function AppTile({
  icon = AppWindow,
  name,
  size = 'sm',
}: {
  icon?: IconGlyph;
  name: string;
  size?: 'sm' | 'lg';
}) {
  const [glyph, tint] = tiles[name] ?? [icon, tints[name.length % tints.length]!];

  return (
    <span
      className={cn(
        'flex shrink-0 items-center justify-center rounded-control',
        tint,
        size === 'lg' ? 'size-12' : 'size-9',
      )}
    >
      <Icon className={cn(size === 'lg' && 'size-6')} name={glyph} size="md" />
    </span>
  );
}
