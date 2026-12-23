/**
 * Copied from SpecFlow `app/navigation/ProductNavigation.tsx`: its brand header, scrolling link list
 * and account footer. The Specification parts stay behind; links and the menu come from outside.
 */
import { APP_NAVIGATION_INLINE_PADDING, ScrollArea, Separator } from '@nevo/ui';
import type { ReactNode } from 'react';

export function ProductNavigationFrame({
  brand,
  children,
  footer,
  label,
}: {
  readonly brand: ReactNode;
  /** `NavigationRow` items. */
  readonly children: ReactNode;
  readonly footer: ReactNode;
  readonly label: string;
}) {
  return (
    <div
      className="flex min-h-0 flex-1 flex-col"
      style={{ paddingInline: APP_NAVIGATION_INLINE_PADDING }}
    >
      <div className="shrink-0 py-5 pr-12">{brand}</div>
      <Separator />
      <nav aria-label={label} className="flex min-h-0 flex-1 flex-col">
        {/* The list already holds focusable links: no extra Tab stop and no extra landmark. */}
        <ScrollArea className="min-h-0 flex-1" contentClassName="py-4" tabIndex={-1}>
          <ul className="m-0 grid list-none gap-0.5 p-0">{children}</ul>
        </ScrollArea>
      </nav>
      <Separator />
      <div
        // The shared shell footer height: one line across the shell.
        className="box-content flex h-shell-footer shrink-0 items-center"
        style={{ paddingBottom: 'env(safe-area-inset-bottom)' }}
      >
        {footer}
      </div>
    </div>
  );
}
