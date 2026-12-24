import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';

import { assignRole, useScopeDraft } from '../../access';
import { useRoleDimensions } from '../../roles';
import { createAccount } from '../api';
import { useUsers } from '../data';

export const NO_ROLE = '-';

interface Invitation {
  userName: string;
  email: string;
  roleId: string;
}

/** A new user and their first role: two requests, so when only the role was refused, a second try does not create the user again. */
export function useInvitation() {
  const queries = useQueryClient();
  const { users } = useUsers();
  const [id] = useState(() => crypto.randomUUID());
  const [draft, setDraft] = useState<Invitation>({ userName: '', email: '', roleId: NO_ROLE });
  const [created, setCreated] = useState(false);
  const scope = useScopeDraft(useRoleDimensions(draft.roleId));
  const email = draft.email.trim();

  return {
    id,
    draft,
    change: (next: Partial<Invitation>) => setDraft((current) => ({ ...current, ...next })),
    /** Where the role applies. */
    scope,
    /** The user is there already, only the role is missing. */
    created,
    /** Somebody else with this address: IAM allows it, but it is mostly a mistake. */
    sameEmail: users.find(
      (user) => user.id !== id && email !== '' && user.email.toLowerCase() === email.toLowerCase(),
    ),
    /** Returns the address the invitation went to. */
    async send() {
      if (!created) {
        await createAccount(id, draft.userName.trim(), email);
        setCreated(true);
        void queries.invalidateQueries({ queryKey: ['accounts'] });
      }
      if (draft.roleId !== NO_ROLE) {
        await assignRole(id, draft.roleId, scope.scope);
      }

      return email;
    },
  };
}
