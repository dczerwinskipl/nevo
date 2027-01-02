import { doneAnswer, failureAnswer, isSignedOutError, type Answer } from '../api/answer';
import { operationId } from '../api/operation';
import { signIn } from '../session';
import { KEPT_FOR, stepStore, type Unfinished } from './steps';

/** An operation: its name in the tab, and its request. */
export interface Operation<Contents extends object> {
  name: string;
  send: (command: Contents & { operationId: string }) => Promise<unknown>;
  /**
   * What is made anew with each press and so does not say whether the contents are the same, such as the id of a new
   * reservation. The version never does.
   */
  made?: readonly (keyof Contents & string)[];
}

export interface Settled<Contents> {
  answer: Answer;
  /** What was sent: the contents of the unfinished operation when it was repeated. */
  contents: Contents;
  /** An unfinished operation was sent once more. */
  repeated: boolean;
}

/** Whether a press of this operation now would repeat the unfinished one of the step, if its contents are the same. */
export function repeats(step: string, name: string) {
  const before = stepStore().unfinished(step);

  return before !== undefined && before.operation === name && Date.now() - before.at < KEPT_FOR;
}

/**
 * Says at the step that what was repeated is done but was changed since, when the version that the answer names is not
 * the one read now (N4). Whether it was said; then the usual notification is not.
 */
export function sayChangedSince(
  step: string,
  action: string,
  answered: string | null | undefined,
  present: string | undefined,
) {
  const changed = typeof answered === 'string' && present !== undefined && present !== answered;
  if (changed) {
    stepStore().say(step, { action, kind: 'changed' });
  }

  return changed;
}

/**
 * Tells that an action is done with `message`, and reads the present state with `read`. A repetition of an unfinished
 * operation (`since`: the version it was answered with) is told only after the reading, as done or, at `step`, as
 * changed since (N4). `present`: the version in what was read, when the step can still say something about it.
 */
export async function tellDone<Read>({
  since,
  step,
  action,
  message,
  read,
  present,
}: {
  since: string | null | undefined;
  step: string;
  action: string;
  message: () => void;
  read: () => Promise<Read>;
  present: (read: Read) => string | undefined;
}) {
  if (since === undefined) {
    message();
  }
  const result = await read();
  const changed = since !== undefined && sayChangedSince(step, action, since, present(result));
  if (since !== undefined && !changed) {
    message();
  }

  return { read: result, changed };
}

const same = (one: object, other: object, made: readonly string[]) => {
  const text = (value: object) =>
    JSON.stringify(
      Object.entries(value)
        .filter(([name]) => name !== 'version' && !made.includes(name))
        .sort(([a], [b]) => a.localeCompare(b)),
    );

  return text(one) === text(other);
};

/**
 * Sends an operation of a step, one at a time: `undefined` while another one runs. It is kept in the tab before it is
 * sent. Unfinished and with the same contents it is repeated as it was, with its identity and its old version (N2);
 * every answer but `unknown` forgets it. `again`: this one is sent, as it is, and no identity is made.
 */
export async function runOperation<Contents extends object>(
  step: string,
  { name, send, made = [] }: Operation<Contents>,
  contents: Contents,
  again?: Unfinished,
  action?: string,
): Promise<Settled<Contents> | undefined> {
  const store = stepStore();
  if (store.running(step)) {
    return undefined;
  }
  const before = store.unfinished(step);
  const reused = again ?? (before && repeats(step, name) && same(before.contents, contents, made) ? before : undefined);
  const unfinished = reused ?? {
    id: operationId(),
    operation: name,
    // An interface of a command is not a record to the compiler; the tab keeps and reads it as one.
    contents: { ...contents } as Record<string, unknown>,
    at: Date.now(),
  };
  // Kept under this operation's name, so these are the contents of this operation.
  const sent = unfinished.contents as Contents;
  const stop = store.run(step, action);
  store.say(step, undefined);
  store.keep(step, unfinished);
  let answer: Answer;
  try {
    answer = doneAnswer(await send({ ...sent, operationId: unfinished.id }));
  } catch (error) {
    if (isSignedOutError(error)) {
      // No answer: the operation stays unfinished, and is there after the sign-in.
      void signIn();
      answer = { kind: 'unknown' };
    } else {
      answer = failureAnswer(error);
    }
  } finally {
    stop();
  }
  if (answer.kind !== 'unknown') {
    store.forget(step, unfinished.id);
  }

  return { answer, contents: sent, repeated: reused !== undefined };
}
