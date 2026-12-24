import { Button, cn, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

/** Says how many people the change is about before it is saved. */
export function SaveBar({
  affected,
  disabled,
  onCancel,
  onSave,
}: {
  /** Not said when it is not known. */
  affected?: number;
  disabled: boolean;
  onCancel: () => void;
  onSave: () => void;
}) {
  const { t } = useTranslation();
  const { supportsSplit } = useWorkspaceCapabilities();

  return (
    <div
      className={cn(
        'bottom-0 flex flex-wrap items-center justify-between gap-3 border-t border-border-subtle bg-surface py-4',
        // The sheet of a phone hides its overflow, so nothing sticks inside it.
        supportsSplit ? 'sticky' : 'fixed inset-x-0 z-10 px-4',
      )}
    >
      <Typography as="div" className="text-content-secondary" variant="body-sm">
        {affected ? t('roleChange', { count: affected }) : null}
      </Typography>
      <div className="flex gap-2">
        <Button disabled={disabled} variant="secondary" onClick={onCancel}>
          {t('cancel')}
        </Button>
        <Button disabled={disabled} onClick={onSave}>
          {t('saveChanges')}
        </Button>
      </div>
    </div>
  );
}
