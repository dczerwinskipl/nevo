import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useFormat } from '../../../shared/format';
import { useNotify } from '../../../shared/notify';
import { changeRole } from '../api';
import { type Role, rolesKey } from '../read-model';
import { choose, isChanged, type RoleChanges, withChanges } from './roleDraft';

export interface RoleEdit {
  /** What the role will allow once it is saved. */
  allowed: ReadonlySet<string>;
  changed: boolean;
  /** Why the last save was refused. */
  error: Error | null;
  saving: boolean;
  /** Chooses `next` out of the permissions of one application. */
  choose: (application: readonly string[], next: readonly string[]) => void;
  cancel: () => void;
  save: () => void;
}

const none: RoleChanges = new Map();

/**
 * The permissions of a role from the first change to the saved one. It lives with the page, so a
 * change, a running save and its refusal all outlast a switch of tabs. The changes stay when the role
 * is loaded again, and nothing changes while they are being saved.
 */
export function useRoleEdit(role?: Role): RoleEdit {
  const { t } = useTranslation();
  const format = useFormat();
  const notify = useNotify();
  const queries = useQueryClient();
  const [draft, setDraft] = useState<{ roleId?: string; changes: RoleChanges }>({ changes: none });
  const roleId = role?.roleId;
  const permissions = role?.permissions ?? [];
  const changes = draft.roleId === roleId ? draft.changes : none;
  const allowed = withChanges(permissions, changes);

  const send = useMutation({
    mutationFn: ({ roleId, permissions }: { roleId: string; name: string; permissions: string[] }) =>
      changeRole(roleId, permissions),
    // The answer is about the role that was sent, another one may be open by now.
    onSuccess: async (_, { name, permissions, roleId }) => {
      // The saved state is there before the draft goes, so the old one does not show up in between.
      queries.setQueryData<Role[]>(rolesKey, (roles) =>
        roles?.map((item) => (item.roleId === roleId ? { ...item, permissions } : item)),
      );
      setDraft((current) => (current.roleId === roleId ? { changes: none } : current));
      notify(t('done.changeRole', { name }));
      // A role is in the access of its users, in the effective permissions and in the log.
      await queries.invalidateQueries();
    },
  });
  const sent = send.variables?.roleId === roleId;
  const saving = sent && send.isPending;

  return {
    allowed,
    changed: isChanged(permissions, changes),
    error: sent ? send.error : null,
    saving,
    choose(application, next) {
      if (!saving) {
        setDraft({ roleId, changes: choose(permissions, changes, application, next) });
      }
    },
    cancel() {
      setDraft({ changes: none });
      send.reset();
    },
    save() {
      if (role && !saving) {
        send.mutate({ roleId: role.roleId, name: format.role(role), permissions: [...allowed] });
      }
    },
  };
}
