import {
  Alert,
  AppContent,
  AppContentContainer,
  AppWorkspace,
  AppWorkspaceBody,
  BreadcrumbItem,
  Breadcrumbs,
  Button,
  Icon,
  Skeleton,
  Typography,
  WorkspaceHeader,
  cn,
  useWorkspaceCapabilities,
  type IconGlyph,
  type WorkspaceHeaderProps,
} from '@nevo/ui';
import { AppWindow, ChartColumn, Files, Receipt, ShieldCheck } from 'lucide-react';
import type { ComponentProps, ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { reasonOf, statusOf, type Scope } from './api';
import { useFormat } from './format';

/** Every page: a header over one sheet, which stops growing at the width set in `app.css`. */
export function Page({
  back,
  children,
  contentClassName,
  error,
  header,
  onRetry,
}: {
  back?: { label: string; onBack: () => void };
  children: ReactNode;
  contentClassName?: string;
  error?: Error | null;
  header: WorkspaceHeaderProps;
  onRetry?: () => unknown;
}) {
  const { t } = useTranslation();
  return (
    <AppWorkspace fit="bounded" labels={{ openNavigation: t('navigation.open') }}>
      <AppWorkspace.Primary
        back={back}
        header={
          <WorkspaceHeader
            labels={{ moreActions: t('actions'), menuActions: t('actions') }}
            {...header}
          />
        }
      >
        <AppContent>
          <AppWorkspaceBody contentClassName={contentClassName} scroll="area">
            <AppContentContainer className="@container/page" size="full">
              {error ? <LoadError error={error} onRetry={onRetry} /> : children}
            </AppContentContainer>
          </AppWorkspaceBody>
        </AppContent>
      </AppWorkspace.Primary>
    </AppWorkspace>
  );
}

function LoadError({ error, onRetry }: { error: Error; onRetry?: () => unknown }) {
  const { t } = useTranslation();
  const forbidden = statusOf(error) === 403;

  return (
    <Alert
      actions={
        onRetry && !forbidden ? (
          <Button size="sm" variant="secondary" onClick={() => void onRetry()}>
            {t('retry')}
          </Button>
        ) : undefined
      }
      role="alert"
      title={t(forbidden ? 'error.forbidden' : 'error.load')}
      tone="danger"
    >
      {forbidden ? t('error.forbiddenHint') : reasonOf(error)}
    </Alert>
  );
}

/** Why a dialog could not do what was asked. */
export function ActionError({ error }: { error: Error | null }) {
  const { t } = useTranslation();
  const reason = error && reasonOf(error);

  return error ? (
    <Alert role="alert" title={t('error.action')} tone="danger">
      {statusOf(error) === 403
        ? t('error.forbiddenHint')
        : reason?.startsWith('The redirect URI')
          ? t('error.redirect')
          : reason?.endsWith('is already registered.')
            ? t('error.taken')
            : reason}
    </Alert>
  ) : null;
}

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

/** Who has it: faces first, the number after them. */
export function Faces({ names }: { names: string[] }) {
  const { t } = useTranslation();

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

/** The top of a page about one thing: what it is and the main thing to do with it. */
export const Heading = ({
  action,
  lead,
  name,
  summary,
}: {
  action?: ReactNode;
  lead?: ReactNode;
  name: string;
  summary?: ReactNode;
}) => (
  <div className="flex min-w-0 flex-wrap items-center justify-between gap-x-6 gap-y-4">
    <div className="flex min-w-0 items-center gap-4">
      {lead}
      <div className="grid min-w-0 gap-1.5">
        <Typography as="h1" className="[overflow-wrap:anywhere]" variant="title-lg">
          {name}
        </Typography>
        {summary ? (
          <Typography as="div" className="text-content-secondary" variant="body-sm">
            {summary}
          </Typography>
        ) : null}
      </div>
    </div>
    {action}
  </div>
);

/** Wide screens name the way back in the trail, stacked ones have the workspace's back button. */
export function useTrail(parent: string, onParent: () => void, current = '…'): ReactNode {
  const { t } = useTranslation();
  const { supportsSplit } = useWorkspaceCapabilities();

  return supportsSplit ? (
    <Breadcrumbs label={t('location')}>
      <BreadcrumbItem onPress={onParent}>{parent}</BreadcrumbItem>
      <BreadcrumbItem current>{current}</BreadcrumbItem>
    </Breadcrumbs>
  ) : undefined;
}

/** The first label starts on the line of the headings below it. */
export const tabListClass =
  'mx-[calc(var(--app-body-padding-inline)*-1)] w-auto max-w-none px-[calc(var(--app-body-padding-inline)-var(--spacing-control-padding-default)-2px)]';

/** The action of a section or a row. A borderless label ends on the edge of the bordered buttons above it. */
export function Act({ variant = 'secondary', ...props }: ComponentProps<typeof Button>) {
  return (
    <Button
      className={cn('shrink-0', variant === 'ghost' && '-mr-(--spacing-control-padding-compact)')}
      labelOverflow="nowrap"
      size="sm"
      variant={variant}
      {...props}
    />
  );
}

export const Sections = ({ children }: { children: ReactNode }) => (
  <div className="grid min-w-0 grid-cols-1 gap-10">{children}</div>
);

/** A part of a tab sits on the sheet itself: a heading and rows, no box inside the box. */
export function Section({
  action,
  children,
  empty,
  title,
}: {
  action?: ReactNode;
  children: ReactNode;
  /** Said instead of the rows when there are none. */
  empty?: string | false;
  title: string;
}) {
  return (
    <section className="grid min-w-0 grid-cols-1 gap-2">
      <div className="flex min-h-control-height-compact items-center justify-between gap-4">
        <Typography as="h2" variant="title-md">
          {title}
        </Typography>
        {action}
      </div>
      {empty ? (
        <Typography className="py-3.5 text-content-secondary" variant="body-sm">
          {empty}
        </Typography>
      ) : (
        <Entries>{children}</Entries>
      )}
    </section>
  );
}

export const Entries = ({ children }: { children: ReactNode }) => (
  <ul className="m-0 min-w-0 list-none divide-y divide-border-subtle p-0">{children}</ul>
);

/**
 * The one row of every page, so the eye goes down the same three lines on all of them:
 * what it is, what is worth knowing about it, and what can be done or when it happened.
 */
export function Entry({
  action,
  attention = false,
  detail,
  fact = false,
  icon,
  note,
  title,
}: {
  action?: ReactNode;
  attention?: boolean;
  detail?: ReactNode;
  /** A label and its value: the value leads, the label is quiet. */
  fact?: boolean;
  icon: IconGlyph;
  note?: ReactNode;
  title: ReactNode;
}) {
  return (
    <li className="flex min-w-0 items-start gap-3 py-3.5">
      <span
        className={cn(
          'flex h-[1lh] shrink-0 items-center text-title-sm',
          attention ? 'text-status-attention' : 'text-content-secondary',
        )}
      >
        <Icon name={icon} size="md" />
      </span>
      <div className="grid min-w-0 flex-1 grid-cols-1 gap-x-6 gap-y-1 @min-[44rem]/page:grid-cols-[16rem_minmax(0,1fr)]">
        <div className="grid min-w-0 gap-0.5">
          <Typography
            as="h3"
            className={cn('[overflow-wrap:anywhere]', fact && 'text-content-secondary')}
            variant={fact ? 'body-md' : 'title-sm'}
          >
            {title}
          </Typography>
          {note ? (
            <Typography as="div" className="text-content-secondary" variant="body-sm">
              {note}
            </Typography>
          ) : null}
        </div>
        {detail ? (
          <Typography
            as="div"
            className={cn(
              '[overflow-wrap:anywhere]',
              fact ? 'text-content-primary' : 'text-content-secondary @min-[44rem]/page:pt-0.5',
            )}
            variant={fact ? 'body-md' : 'body-sm'}
          >
            {detail}
          </Typography>
        ) : null}
      </div>
      {/* Centred on the title line, without making the row taller than one without an action. */}
      {action ? <div className="flex h-[1lh] shrink-0 items-center text-title-sm">{action}</div> : null}
    </li>
  );
}

export const When = ({ children }: { children: ReactNode }) => (
  <Typography
    as="span"
    className="whitespace-nowrap text-content-secondary tabular-nums"
    variant="body-sm"
  >
    {children}
  </Typography>
);

/** Where a role or a permission applies: "Firmy: Nordwind Logistics". */
export function ScopeText({ scope }: { scope: Scope }) {
  const format = useFormat();

  return format.scope(scope).map(({ name, values }) => (
    <div key={name}>
      {name}: <span className="text-content-primary">{values}</span>
    </div>
  ));
}

/** The place of rows that are on their way. */
export function LoadingRows({ rows = 5 }: { rows?: number }) {
  const { t } = useTranslation();

  return (
    <div aria-label={t('loading')} className="grid gap-6 py-3" role="status">
      {Array.from({ length: rows }, (_, index) => (
        <div className="flex items-center gap-3" key={index}>
          <Skeleton className="size-9 rounded-full" />
          <div className="grid flex-1 gap-2">
            <Skeleton className="h-3.5 w-40" />
            <Skeleton className="h-3 w-56 max-w-full" />
          </div>
        </div>
      ))}
    </div>
  );
}
