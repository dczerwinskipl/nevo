import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query';

import { isForbidden, isSignedOutError } from '../shared/api/answer';
import { signIn } from '../shared/session';

/** The access token has expired: signing in again is silent while the session at the identity host lasts. */
const onError = (error: Error) => {
  if (isSignedOutError(error)) {
    void signIn();
  }
};

/** Nothing is pushed, so what is on the screen is read again when the user comes back to the window. */
export const createQueries = () =>
  new QueryClient({
    defaultOptions: { queries: { retry: false, staleTime: 30_000, refetchOnWindowFocus: 'always' } },
    mutationCache: new MutationCache({ onError }),
    queryCache: new QueryCache({
      // What the user may no longer read leaves the cache, and with it every screen (V4). The error stays, so nothing
      // is read in a loop. No read model can forget this.
      onError: (error, query) => {
        onError(error);
        if (isForbidden(error)) {
          query.setState({ data: undefined });
        }
      },
    }),
  });
