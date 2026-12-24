import { useState } from 'react';

import { useClients } from '../read-model';
import { type ApplicationDraft, isReady, newClient } from './newClient';

export function useApplicationDraft() {
  const clients = useClients();
  const [draft, setDraft] = useState<ApplicationDraft>({
    name: '',
    kind: 'web',
    signedIn: '',
    signedOut: '',
  });
  const client = newClient(
    draft,
    clients.data?.map(({ clientId }) => clientId),
  );

  return {
    draft,
    change: (next: Partial<ApplicationDraft>) => setDraft((current) => ({ ...current, ...next })),
    client,
    ready: isReady(client, draft.kind),
  };
}
