import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue, useAppContentScrollOwner } from '@nevo/ui';
import { useEffect, useState, type ReactNode, type RefObject } from 'react';
import { createPortal } from 'react-dom';


export interface View<Id extends string> {
  id: Id;
  /** The name as text. */
  name: string;
  /** What the tab says: the name, or the name with more. */
  label: ReactNode;
  /** What the tab says on a phone; a screen reader still hears the name. */
  shortLabel?: string;
}

/**
 * The name of the view between the floating buttons of a phone, once the tabs have scrolled away. Nevo UI has no part
 * for it on the main page, so it lies over the page at the height of those buttons.
 */
export function FloatingViewName<Id extends string>({
  label,
  views,
  value,
  onChange,
  tabs,
}: {
  label: string;
  views: readonly View<Id>[];
  value: Id;
  onChange: (value: Id) => void;
  tabs: RefObject<HTMLElement | null>;
}) {
  const scroll = useAppContentScrollOwner();
  const element = scroll?.element;
  const [gone, setGone] = useState(false);

  useEffect(() => {
    if (!element) {
      return;
    }
    const look = () =>
      setGone(!!tabs.current && tabs.current.getBoundingClientRect().bottom <= element.getBoundingClientRect().top);
    look();
    element.addEventListener('scroll', look, { passive: true });

    return () => element.removeEventListener('scroll', look);
  }, [element, tabs]);

  if (!gone) {
    return null;
  }

  return createPortal(
    <div className="pointer-events-none fixed inset-x-0 top-[max(0.75rem,env(safe-area-inset-top))] z-20 flex justify-center">
      <div className="pointer-events-auto max-w-[60vw]">
        <Select
          onValueChange={(next) => {
            element?.scrollTo({ top: 0 });
            onChange(next as Id);
            // This name goes away with the scroll; the keyboard goes on from the chosen tab, once the list has closed.
            const chosen = views.findIndex((view) => view.id === next);
            setTimeout(() => tabs.current?.querySelectorAll<HTMLElement>('[role=tab]')[chosen]?.focus(), 50);
          }}
          value={value}
        >
          <SelectTrigger aria-label={label} className="min-h-9 gap-2 rounded-full bg-surface-raised px-4 shadow-(--shadow-floating-nav)">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {views.map((view) => (
              <SelectItem key={view.id} value={view.id}>
                {view.name}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>
    </div>,
    document.body,
  );
}
