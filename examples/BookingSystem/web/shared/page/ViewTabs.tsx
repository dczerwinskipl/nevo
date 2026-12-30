import { Tabs, useWorkspaceLayout } from '@nevo/ui';
import { useRef, type ReactNode } from 'react';

import { FloatingViewName, type View } from './FloatingViewName';
import { usePhoneWindow } from './usePhoneWindow';

/**
 * The views of one list as tabs. On a phone they scroll away with the page, and the name of the present one then floats
 * between the floating buttons.
 */
export function ViewTabs<Id extends string>({
  label,
  views,
  value,
  onChange,
  floating,
  children,
}: {
  /** What the tabs choose, for a screen reader. */
  label: string;
  views: readonly View<Id>[];
  value: Id;
  onChange: (value: Id) => void;
  /** Off while something covers the page. */
  floating: boolean;
  children: ReactNode;
}) {
  const phone = usePhoneWindow();
  // The name belongs to the floating buttons of Nevo UI, which follow its layout and not the width of the window.
  const stacked = useWorkspaceLayout().mode === 'stacked';
  const tabs = useRef<HTMLDivElement>(null);

  return (
    // At the top of the page the tabs touch its heading; under a message of the page they keep their distance.
    <Tabs className="first:-mt-4" onValueChange={(next) => onChange(next as Id)} value={value}>
      {/* Numbers that grow move the row sideways, never the page. */}
      <div className={phone ? '-mx-2 overflow-x-auto' : 'overflow-x-auto'} ref={tabs}>
        <Tabs.List aria-label={label}>
          {views.map((view) => (
            <Tabs.Trigger
              aria-label={phone && view.shortLabel ? view.name : undefined}
              className="whitespace-nowrap"
              key={view.id}
              value={view.id}
            >
              {(phone && view.shortLabel) || view.label}
            </Tabs.Trigger>
          ))}
        </Tabs.List>
      </div>
      {floating && stacked ? (
        <FloatingViewName label={label} onChange={onChange} tabs={tabs} value={value} views={views} />
      ) : null}
      {views.map((view) => (
        <Tabs.Content className="pt-3" key={view.id} value={view.id}>
          {view.id === value ? children : null}
        </Tabs.Content>
      ))}
    </Tabs>
  );
}
