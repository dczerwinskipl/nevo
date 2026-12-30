import {
  bearerTokenCredentials,
  createHttpClient,
  type HttpClient,
  type HttpRequestOptions,
  isHttpClientError,
} from '@nevo/http-client';

import { currentToken } from '../session';

let client: HttpClient | undefined;

/** The booking system answers under the address of the page: its host passes `/api/…` on to the services. */
const booking = () =>
  (client ??= createHttpClient({
    baseURL: new URL('api', document.baseURI).href,
    credentials: bearerTokenCredentials(currentToken),
  }));

export const http = {
  get: <Data>(url: string, options?: HttpRequestOptions) => booking().get<Data>(url, options),
  post: <Data>(url: string, body: unknown) => booking().post<Data>(url, body),
};

export const statusOf = (error: unknown) => (isHttpClientError(error) ? error.status : undefined);
