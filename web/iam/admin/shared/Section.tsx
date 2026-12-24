import { Button, cn, Icon, type IconGlyph, Typography } from '@nevo/ui';
import type { ComponentProps, ReactNode } from 'react';

import type { Scope } from './api/scope';
import { useFormat } from './format';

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
  <Typography as="span" className="whitespace-nowrap text-content-secondary tabular-nums" variant="body-sm">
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
