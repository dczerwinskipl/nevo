/** The right to read was taken away meanwhile. */
export const isForbidden = (error: unknown) => (error as { status?: number } | null)?.status === 403;
