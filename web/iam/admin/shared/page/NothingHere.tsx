import { Button, EmptyState, type IconGlyph } from '@nevo/ui';

import type { Parent } from './Trail';
import { useBack } from './useBack';

/** Instead of a page with nothing to show: what is missing and the way back. */
export function NothingHere({ icon, parent, title }: { icon: IconGlyph; parent: Parent; title: string }) {
  const back = useBack(parent);

  return (
    <EmptyState
      actions={
        <Button variant="secondary" onClick={back.onBack}>
          {back.label}
        </Button>
      }
      icon={icon}
      title={title}
      variant="pane"
    />
  );
}
