import { Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/FormDialog';
import { useNotify } from '../../../shared/notify';
import type { User } from '../data';
import { useRemoveAll } from './useRemoveAll';

/** It works at once and for everything the user has open, so it is asked first. */
export function RemoveAccessDialog({
  kind,
  name,
  onClose,
  sourceIds,
  user,
}: {
  kind: 'role' | 'permission';
  name: string;
  onClose: () => void;
  sourceIds: string[];
  user: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const removeAll = useRemoveAll(kind, sourceIds);

  return (
    <FormDialog
      danger
      description={t(`remove.${kind}.description`)}
      submit={removeAll}
      submitLabel={t(kind === 'role' ? 'removeRole' : 'removePermission')}
      title={t(`remove.${kind}.title`)}
      onClose={onClose}
      onDone={() => notify(t(`done.remove.${kind}`, { name }))}
    >
      <Typography className="[overflow-wrap:anywhere]" variant="body-md">
        {t('remove.what', { name, user: user.name })}
      </Typography>
    </FormDialog>
  );
}
