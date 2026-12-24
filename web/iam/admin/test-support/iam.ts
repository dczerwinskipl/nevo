import type { HttpRequestOptions } from '@nevo/http-client';

/**
 * IAM in a test, in place of `http` of shared/api/http. A test says what the API answers:
 * `vi.mock('…/shared/api/http', async (original) => ({ ...(await original<object>()), http: (await import('…/test-support/iam')).iam }))`
 */
export const iam = {
  answers: {} as Record<string, (params: Record<string, unknown>) => unknown>,
  /** What the console wrote, with the way to answer it. */
  writes: [] as { url: string; body: unknown; accept: () => void; refuse: (error: Error) => void }[],
  get: (url: string, { params = {} }: HttpRequestOptions = {}) =>
    new Promise((resolve, reject) => {
      const answer = iam.answers[url];
      if (!answer) {
        reject(new Error(`The test has no answer for ${url}.`));

        return;
      }
      try {
        resolve(structuredClone(answer(params as Record<string, unknown>)));
      } catch (error) {
        reject(error as Error);
      }
    }),
  post: (url: string, body: unknown) =>
    new Promise<void>((accept, refuse) => {
      iam.writes.push({ url, body, accept, refuse });
    }),
};
