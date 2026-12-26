import { useTranslation } from 'react-i18next';

import { FormDialog } from '../../../shared/form/FormDialog';
import { useNotify } from '../../../shared/notify';
import type { User } from '../../users/read-model';
import type { GivenAccess } from '../given';
import { ScopeFields } from '../scope/ScopeFields';
import { useScopeDraft } from '../scope/useScopeDraft';
import { useChangeScope } from './useChangeScope';

/** Where a role or a permission of a user applies. */
export function ScopeDialog({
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
  const { added, change } = useChangeScope(user.id, access);
  const draft = useScopeDraft(Object.keys(access.scope.dimensions), access.scope);
  const { name } = access;

  return (
    <FormDialog
      description={t('changeScope.description', { name, user: user.name })}
      errorTitle={added ? t('changeScope.oldLeft') : undefined}
      ready={draft.ready}
      submit={() => change(draft.scope)}
      submitLabel={t('save')}
      title={t('changeScope.title')}
      onClose={onClose}
      onDone={() => notify(t('done.changeScope', { name }))}
    >
      {added ? null : <ScopeFields draft={draft} />}
    </FormDialog>
  );
}
