import { Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import { changeAccount } from '../api';
import type { User } from '../read-model';
import { actionKey, type UserAction } from './actions';

/** What an action does is said here, when it is about to happen, not on the page. */
export function UserActionDialog({
  action,
  onClose,
  onDone,
  user,
}: {
  action: UserAction;
  onClose: () => void;
  onDone?: () => void;
  user: User;
}) {
  const { t } = useTranslation();
  const notify = useNotify();
  const key = actionKey(action, user);

  return (
    <FormDialog
      danger={action === 'delete'}
      description={t(`confirm.${key}.description`)}
      submit={() => changeAccount(action, user.id)}
      submitLabel={t(`confirm.${key}.submit`)}
      title={t(`confirm.${key}.title`)}
      onClose={onClose}
      onDone={() => {
        onDone?.();
        notify(t(`done.${key}`, { name: user.name, email: user.email }));
      }}
    >
      <Typography className="[overflow-wrap:anywhere]" variant="body-md">
        {action === 'reset-password' ? user.email : user.name}
      </Typography>
    </FormDialog>
  );
}
