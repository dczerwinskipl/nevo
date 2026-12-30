/** The right to read was taken away meanwhile. */
export const isForbidden = (error: unknown) => (error as { status?: number } | null)?.status === 403;

/** It is not there, or it is in a hotel without the right: the two are one answer. */
export const isNotFound = (error: unknown) => (error as { status?: number } | null)?.status === 404;
