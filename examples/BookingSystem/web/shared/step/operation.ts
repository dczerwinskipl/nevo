import { doneAnswer, failureAnswer, isSignedOutError, type Answer } from '../api/answer';
import { operationId } from '../api/operation';
import { signIn } from '../session';
import { KEPT_FOR, stepStore } from './steps';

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
 * every answer but `unknown` forgets it.
 */
export async function runOperation<Contents extends object>(
  step: string,
  { name, send, made = [] }: Operation<Contents>,
  contents: Contents,
): Promise<Settled<Contents> | undefined> {
  const store = stepStore();
  if (store.running(step)) {
    return undefined;
  }
  const before = store.unfinished(step);
  const unfinished =
    before && before.operation === name && Date.now() - before.at < KEPT_FOR && same(before.contents, contents, made)
      ? before
      : { id: operationId(), operation: name, contents: { ...contents } as Record<string, unknown>, at: Date.now() };
  const sent = unfinished.contents as Contents;
  store.setRunning(step, true);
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
    store.setRunning(step, false);
  }
  if (answer.kind !== 'unknown') {
    store.forget(step, unfinished.id);
  }

  return { answer, contents: sent };
}
