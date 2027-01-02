/**
 * The only reader of an answer: nothing else looks at the status of a response or at the code in its problem document.
 */
export type Answer =
  /** `version`: of what was written; `null` after a deletion. */
  | { kind: 'done'; version: string | null }
  /** Somebody else changed the entity since the version that was sent. */
  | { kind: 'conflict' }
  /** A business rule, with its code. */
  | { kind: 'refused'; code: string }
  | { kind: 'gone' }
  | { kind: 'forbidden' }
  /** The identity of the operation is too old to be carried out, or to be asked about. */
  | { kind: 'too-old' }
  /** No answer, a server error, "try again later", or anything not known here. It may have been done. */
  | { kind: 'unknown' };

/** As the HTTP client has it: the status of the response, and its problem document. */
function responseOf(error: unknown) {
  // Anything can be thrown: the two fields are looked at and checked below.
  const { status, data } = (error ?? {}) as { status?: unknown; data?: { nevoCode?: unknown } | null };

  return {
    status: typeof status === 'number' ? status : undefined,
    code: typeof data?.nevoCode === 'string' ? data.nevoCode : undefined,
  };
}

export const isForbidden = (error: unknown) => responseOf(error).status === 403;

/** It is not there, or it is in a hotel without the right: the two are one answer. */
export const isNotFound = (error: unknown) => responseOf(error).status === 404;

/** The sign-in has ended. That is no answer about anything: the application signs in again. */
export const isSignedOutError = (error: unknown) => responseOf(error).status === 401;

export function doneAnswer(body: unknown): Answer {
  // The body of a response can be anything: only a string counts as a version.
  const version = (body as { version?: unknown } | null | undefined)?.version;

  return { kind: 'done', version: typeof version === 'string' ? version : null };
}

/** An ended sign-in is thrown on, to whoever signs in again. */
export function failureAnswer(error: unknown): Answer {
  const { status, code } = responseOf(error);
  if (status === 401) {
    throw error;
  }
  // Errors of our own code: unknown for the user, said to whoever looks into the console.
  if (status === 400 || code === 'operation.reused') {
    console.error('The request was not accepted.', code ?? status);

    return { kind: 'unknown' };
  }
  if (status === 403) {
    return { kind: 'forbidden' };
  }
  if (status === 404) {
    return { kind: 'gone' };
  }
  if (status !== 409 || code === undefined || code === 'operation.try-again') {
    return { kind: 'unknown' };
  }
  if (code === 'operation.expired') {
    return { kind: 'too-old' };
  }

  return code === 'concurrency-conflict' ? { kind: 'conflict' } : { kind: 'refused', code };
}
