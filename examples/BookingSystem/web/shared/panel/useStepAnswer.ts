import { useRouter } from '@tanstack/react-router';
import { useContext, useLayoutEffect, useRef, useState } from 'react';

import { useFailures, type LeftFailure, type Receiver } from './failures';
import { PanelContext, withoutSlash } from './panel';

/** One press of an action in a step of a panel, and where its answer goes. */
export interface Press<Answer> {
  /** The step with the pressed button was closed since the press, also when it is open again now. */
  left: () => boolean;
  /** The same action of this panel was pressed again since. */
  overtaken: () => boolean;
  /** Ends a press whose answer has nothing to say any more. */
  drop: () => void;
  /**
   * Gives the answer to the open step, or, when the step was left, `failure` to the list. Once for a press.
   * `failure` is missing for an answer that means "done".
   */
  answer: (answer: Answer, failure?: LeftFailure) => void;
}

/**
 * Tells a failure in one place: above the button while the step is open, otherwise above the list. The address says
 * whether the step was left, not the component: a phone keeps the former step for the time of the transition, and a
 * change between the wide and the phone layout builds the panel again. `receive` of the panel that is built now gets
 * the answer. `name`: the action, to tell it from others of the same panel.
 */
export function useStepAnswer<Answer>(name: string, receive: (answer: Answer, rebuilt: boolean) => void) {
  const router = useRouter();
  const panel = useContext(PanelContext);
  const { tell, receivers, presses } = useFailures();
  const key = `${name} ${panel?.key}`;
  const latest = useRef(receive);
  useLayoutEffect(() => {
    latest.current = receive;
  });
  const [own] = useState(() => (answer: Answer, rebuilt: boolean) => latest.current(answer, rebuilt));
  useLayoutEffect(() => {
    const built = receivers.get(key) ?? new Set<Receiver>();
    receivers.set(key, built.add(own as Receiver));

    return () => void built.delete(own as Receiver);
  }, [receivers, key, own]);

  return function press(): Press<Answer> {
    const step = () => withoutSlash(router.history.location.pathname);
    const pressedAt = step();
    const mine = {};
    presses.set(key, mine);
    let gone = false;
    const stop = router.history.subscribe(() => {
      gone ||= step() !== pressedAt;
    });
    const left = () => gone || step() !== pressedAt;

    return {
      left,
      overtaken: () => presses.get(key) !== mine,
      drop: stop,
      answer(answer, failure) {
        gone = left();
        stop();
        const open = gone ? [] : ([...(receivers.get(key) ?? [])] as (typeof own)[]);
        for (const receiver of open) {
          receiver(answer, receiver !== own);
        }
        if (!open.length && failure) {
          tell(failure);
        }
      },
    };
  };
}
