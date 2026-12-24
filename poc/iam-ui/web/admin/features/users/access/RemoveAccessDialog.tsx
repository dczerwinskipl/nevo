import { Typography } from '@nevo/ui';
import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/FormDialog';
import { useNotify } from '../../../shared/notify';
import type { User } from '../data';
import { revokeAssignment, revokeGrant } from './api';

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
  const queries = useQueryClient();

  return (
    <FormDialog
      danger
      description={t(`remove.${kind}.description`)}
      submit={async () => {
        try {
          for (const id of sourceIds) {
            await (kind === 'role' ? revokeAssignment : revokeGrant)(id);
          }
        } finally {
          // Also after a refusal: a part of it may be gone already.
          void queries.invalidateQueries();
        }
      }}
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
