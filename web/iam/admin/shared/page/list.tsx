import { cn, InformationList, OverflowMenu, Typography } from '@nevo/ui';
import type { CSSProperties, ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

/** A list whose rows open a page. `columns` is the grid of a wide screen; a narrow one shows the title and the first cell. */
export function List({
  children,
  columns,
  heads,
  style,
}: {
  children: ReactNode;
  columns: string;
  heads: string[];
  style?: CSSProperties;
}) {
  return (
    // Rows keep their hover inset, their text starts on the edge of the header.
    <div className="-mx-2 grid min-w-0 grid-cols-1 gap-1" style={style}>
      <div className="flex gap-3 px-2 @max-[48rem]/page:hidden">
        <Typography
          as="div"
          className={cn('grid min-w-0 flex-1 gap-x-5 text-content-secondary', columns)}
          variant="label-sm"
        >
          {heads.map((head) => (
            <span key={head}>{head}</span>
          ))}
        </Typography>
        <span className="w-control-height-compact shrink-0" />
      </div>
      <InformationList>{children}</InformationList>
    </div>
  );
}

/** The link of a row covers all of it; the menu lies above. Row content takes no clicks by itself. */
export const rowLink =
  'pointer-events-auto outline-none after:absolute after:inset-0 after:rounded-control focus-visible:after:outline-2 focus-visible:after:outline-focus-ring';

export function Row({
  cells,
  columns,
  lead,
  link,
  menu,
  sub,
  title,
}: {
  cells: ReactNode[];
  columns: string;
  lead?: ReactNode;
  link: ReactNode;
  menu?: ReactNode;
  sub: ReactNode;
  title: string;
}) {
  return (
    <InformationList.Item className="py-2.5" interactive>
      <InformationList.Content>
        <div className={cn('grid min-w-0 grid-cols-1 gap-x-5 gap-y-2', columns)}>
          <div className="flex min-w-0 items-center gap-3">
            {lead}
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-0.5">
              <Typography as="h2" className="truncate" variant="title-sm">
                {link}
              </Typography>
              <Typography
                as="div"
                className="text-content-secondary [overflow-wrap:anywhere] @min-[48rem]/page:truncate"
                variant="body-sm"
              >
                {sub}
              </Typography>
            </div>
          </div>
          {cells.map((cell, index) => (
            <Typography
              as="div"
              className={cn(
                'min-w-0 text-content-secondary @min-[48rem]/page:truncate',
                (index > 0 || lead) && 'hidden @min-[48rem]/page:block',
              )}
              key={index}
              variant="body-sm"
            >
              {cell}
            </Typography>
          ))}
        </div>
      </InformationList.Content>
      <RowMenu name={title}>{menu}</RowMenu>
    </InformationList.Item>
  );
}

/** Keeps its place in a row without actions. */
export function RowMenu({ children, name }: { children?: ReactNode; name: string }) {
  const { t } = useTranslation();

  return (
    <InformationList.Trailing className="relative z-10 self-center">
      <div className="w-control-height-compact">
        {children ? (
          <OverflowMenu label={name} size="sm" triggerLabel={t('actionsOf', { name })}>
            {children}
          </OverflowMenu>
        ) : null}
      </div>
    </InformationList.Trailing>
  );
}
