import type { AuditEntry } from './read-model';

/** Left out: steps inside another event, and what IAM does by itself when it starts. */
const noise =
  /^(iam\.(catalog|role-template|system-role|role\.created-from)|example\.|authentication\.mfa-required|mfa\.enrollment-started)/;

export const isActivity = ({ action }: AuditEntry) => !noise.test(action);

export const lockedOut = 'account.locked-out';

export const refused = /^authentication\.(failed|rejected)/;

/** Routine is quiet, a change is said clearly, a problem has the colour. */
export const routine =
  /^(authentication\.(succeeded|signed-out)|password\.reset-requested|mfa\.enrollment-authorized)/;

export const problem = /locked-out|[.-](failed|rejected|denied|outcomeunknown)$/;

export const kinds = {
  all: /./,
  problems: problem,
  signIns: /^authentication\./,
  credentials: /^(password|mfa)\.|password-reset|mfa-reset/,
  access: /^iam\./,
  accounts: /^(account|client)\./,
};

export type Kind = keyof typeof kinds;
