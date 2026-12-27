import { Icon, InformationList, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { ChevronRight } from 'lucide-react';

/** A row that opens its panel: the whole of it is the button. On a phone an arrow at the end says so. */
export function PanelRow({
  id,
  name,
  selected,
  onOpen,
}: {
  id: string;
  name: string;
  selected: boolean;
  onOpen: () => void;
}) {
  const { supportsSplit } = useWorkspaceCapabilities();

  return (
    <InformationList.Item data-focus-key={id} interactive selected={selected}>
      <InformationList.Content>
        <button
          aria-current={selected || undefined}
          className="pointer-events-auto min-h-11 w-full cursor-pointer text-left break-words text-content-primary after:absolute after:inset-0"
          onClick={onOpen}
          type="button"
        >
          <Typography as="span" variant="title-sm">
            {name}
          </Typography>
        </button>
      </InformationList.Content>
      {supportsSplit ? null : (
        <InformationList.Trailing className="pointer-events-none self-center">
          <Icon className="text-content-muted" decorative name={ChevronRight} />
        </InformationList.Trailing>
      )}
    </InformationList.Item>
  );
}
