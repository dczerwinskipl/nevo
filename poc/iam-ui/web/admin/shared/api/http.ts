import { bearerTokenCredentials, createHttpClient, isHttpClientError } from '@nevo/http-client';

import { authority, currentToken } from '../session';

export const http = createHttpClient({
  baseURL: `${authority}/iam`,
  credentials: bearerTokenCredentials(currentToken),
});

export const statusOf = (error: unknown) => (isHttpClientError(error) ? error.status : undefined);

/** What IAM says about a refusal, in English only: the API has no codes to translate. */
export function reasonOf(error: Error): string {
  const detail = isHttpClientError(error) && (error.data as { detail?: unknown } | undefined)?.detail;

  return typeof detail === 'string' ? detail : error.message;
}
