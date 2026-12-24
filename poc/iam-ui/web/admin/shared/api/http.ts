import { bearerTokenCredentials, createHttpClient, isHttpClientError } from '@nevo/http-client';

import { authority, currentToken } from '../session';

export const http = createHttpClient({
  baseURL: `${authority}/iam`,
  credentials: bearerTokenCredentials(currentToken),
});

/** The answer of IAM to a request that the console does not even send. */
export class MissingPermission extends Error {}

export const statusOf = (error: unknown) =>
  isHttpClientError(error) ? error.status : error instanceof MissingPermission ? 403 : undefined;

/** What IAM says about a refusal, in English only: the API has no codes to translate. */
export function reasonOf(error: Error): string {
  const detail = isHttpClientError(error) && (error.data as { detail?: unknown } | undefined)?.detail;

  return typeof detail === 'string' ? detail : error.message;
}
