import { Icon, InformationList, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { ChevronRight } from 'lucide-react';
import type { ReactNode } from 'react';

/** A row that opens its panel: the whole of it is the button. On a phone an arrow at the end says so. */
export function PanelRow({
  id,
  name,
  selected,
  onOpen,
  details,
  trailing,
}: {
  id: string;
  name: string;
  selected: boolean;
  onOpen: () => void;
  /** A quiet line under the name. */
  details?: ReactNode;
  /** A short value at the end of the row. */
  trailing?: ReactNode;
}) {
  const { supportsSplit } = useWorkspaceCapabilities();

  return (
    <InformationList.Item data-focus-key={id} interactive selected={selected}>
      <InformationList.Content>
        <button
          aria-current={selected || undefined}
          className={`pointer-events-auto ${details ? '' : 'min-h-11'} w-full cursor-pointer text-left break-words text-content-primary after:absolute after:inset-0`}
          onClick={onOpen}
          type="button"
        >
          <Typography as="span" variant="title-sm">
            {name}
          </Typography>
        </button>
        {details ? (
          <Typography as="p" className="pointer-events-none m-0 text-content-secondary" variant="body-sm">
            {details}
          </Typography>
        ) : null}
      </InformationList.Content>
      {supportsSplit && !trailing ? null : (
        <InformationList.Trailing className="pointer-events-none flex items-center gap-2 self-center">
          {trailing}
          {supportsSplit ? null : <Icon className="text-content-muted" decorative name={ChevronRight} />}
        </InformationList.Trailing>
      )}
    </InformationList.Item>
  );
}
