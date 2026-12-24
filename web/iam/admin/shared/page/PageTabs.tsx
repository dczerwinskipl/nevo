import { Tabs } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import type { ReactNode } from 'react';

/** Tabs that are a part of the address, so a link opens the same one. Changing it is not a step to go back over. */
export function PageTabs<Tab extends string>({
  children,
  label,
  tabs,
  value,
}: {
  /** The open tab. */
  children: ReactNode;
  label: string;
  tabs: readonly (readonly [tab: Tab, name: string])[];
  value: Tab;
}) {
  const navigate = useNavigate();

  return (
    <Tabs
      className="gap-5"
      value={value}
      onValueChange={(next) => void navigate({ to: '.', search: { tab: next as never }, replace: true })}
    >
      {/* The first label starts on the line of the headings below it. */}
      <Tabs.List
        aria-label={label}
        className="mx-[calc(var(--app-body-padding-inline)*-1)] w-auto max-w-none px-[calc(var(--app-body-padding-inline)-var(--spacing-control-padding-default)-2px)]"
      >
        {tabs.map(([tab, name]) => (
          <Tabs.Trigger key={tab} value={tab}>
            {name}
          </Tabs.Trigger>
        ))}
      </Tabs.List>
      <Tabs.Content value={value}>{children}</Tabs.Content>
    </Tabs>
  );
}

/** For the route of a page with tabs: an unknown tab is no tab. */
export const tabSearch =
  <Tab extends string>(tabs: readonly Tab[]) =>
  ({ tab }: Record<string, unknown>): { tab?: Tab } => ({ tab: tabs.find((known) => known === tab) });
