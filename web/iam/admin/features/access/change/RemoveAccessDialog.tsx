import { Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import type { User } from '../../users/read-model';
import type { GivenAccess } from '../given';
import { useRemoveAccess } from './useRemoveAccess';

/** It works at once and for everything the user has open, so it is asked first. */
export function RemoveAccessDialog({
  access,
  onClose,
  user,
}: {
  access: GivenAccess;
  onClose: () => void;
  user: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const remove = useRemoveAccess(access);
  const { kind, name } = access;

  return (
    <FormDialog
      danger
      description={t(`remove.${kind}.description`)}
      submit={remove}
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
