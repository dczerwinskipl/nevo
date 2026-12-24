import {
  bearerTokenCredentials,
  createHttpClient,
  type HttpClient,
  type HttpRequestOptions,
  isHttpClientError,
} from '@nevo/http-client';

import { currentConfig } from '../config';
import { currentToken } from '../session';

let client: HttpClient | undefined;

/** Made with the first request: the address of IAM is known only when the console has started. */
const iam = () =>
  (client ??= createHttpClient({
    baseURL: `${currentConfig().authority}/iam`,
    credentials: bearerTokenCredentials(currentToken),
  }));

export const http = {
  get: <Data>(url: string, options?: HttpRequestOptions) => iam().get<Data>(url, options),
  post: <Data>(url: string, body: unknown) => iam().post<Data>(url, body),
};

/** The answer of IAM to a request that the console does not even send. */
export class MissingPermission extends Error {}

export const statusOf = (error: unknown) =>
  isHttpClientError(error) ? error.status : error instanceof MissingPermission ? 403 : undefined;

/** What IAM says about a refusal, in English only: the API has no codes to translate. */
export function reasonOf(error: Error): string {
  const detail = isHttpClientError(error) && (error.data as { detail?: unknown } | undefined)?.detail;

  return typeof detail === 'string' ? detail : error.message;
}
