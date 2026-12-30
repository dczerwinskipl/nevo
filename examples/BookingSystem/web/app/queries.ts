import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query';

import { statusOf } from '../shared/api/http';
import { signIn } from '../shared/session';

/** The access token has expired: signing in again is silent while the session at the identity host lasts. */
const onError = (error: Error) => {
  if (statusOf(error) === 401) {
    void signIn();
  }
};

/** Nothing is pushed, so what is on the screen is read again when the user comes back to the window. */
export const createQueries = () =>
  new QueryClient({
    defaultOptions: { queries: { retry: false, staleTime: 30_000, refetchOnWindowFocus: 'always' } },
    mutationCache: new MutationCache({ onError }),
    queryCache: new QueryCache({ onError }),
  });
