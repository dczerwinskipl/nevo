import { Button, InlineNote, Spinner, Typography, useWorkspaceLayout, type ButtonVariant } from '@nevo/ui';
import { Fragment, useId, useLayoutEffect, useState, type ReactNode, type Ref } from 'react';
import { useTranslation } from 'react-i18next';

import { useActionBar } from './useActionBar';

export interface BarAction {
  id: string;
  label: string;
  /** The present form of the verb, shown while the action is under way. */
  busyLabel?: string;
  variant?: ButtonVariant;
  disabled?: boolean;
  /** Shares a row with its neighbour that is `half` too; alone it takes the whole row. */
  half?: boolean;
  /** Why it cannot be used, under the button. */
  reason?: string;
  onPress: () => void;
  /** Something final: the question replaces the actions, and `onPress` waits for its answer. */
  question?: {
    text: string;
    confirm: string;
    keep: string;
    /** The version of what is asked about. The question closes when it is another one. */
    about?: string;
  };
}

export interface ActionBarProps {
  actions: readonly BarAction[];
  /** The id of the action that is under way. */
  busy?: string;
  /** Why an action failed; it stands directly above its button. */
  message?: { action: string; content: ReactNode };
  /** Changes when the thing of the panel has another state, also with the same actions. */
  state?: string;
}

/**
 * The height of the fixed bar of a phone, to leave as much room under the content. Nevo UI scrolls the whole page inside
 * clipped layers there, so `position: sticky` does not hold the bar.
 */
function useHeight(element: HTMLElement | null) {
  const [height, setHeight] = useState(0);
  useLayoutEffect(() => {
    if (!element) {
      return;
    }
    const measure = () => setHeight(element.offsetHeight);
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(element);

    return () => observer.disconnect();
  }, [element]);

  return height;
}

/** The actions as rows: two neighbours that are `half` share one. */
function rowsOf(actions: readonly BarAction[]) {
  const rows: BarAction[][] = [];
  for (const action of actions) {
    const last = rows.at(-1);
    if (action.half && last?.length === 1 && last[0]!.half) {
      last.push(action);
    } else {
      rows.push([action]);
    }
  }

  return rows;
}

/**
 * The actions at the lower edge of a panel, one component for all of them: the message above its button, the slow line,
 * the question before something final with the safe button at the edge, and no second click of a double click.
 */
export function ActionBar({ actions, busy, message, state }: ActionBarProps) {
  const { t } = useTranslation();
  const stacked = useWorkspaceLayout().mode === 'stacked';
  const [fixed, setFixed] = useState<HTMLDivElement | null>(null);
  const height = useHeight(fixed);
  const questionId = useId();
  const { barRef, safeRef, ...bar } = useActionBar({ actions, busy, failed: message?.action, state });
  const asked = actions.find((action) => action.id === bar.asking);

  const button = ({
    id,
    label,
    busyLabel,
    variant,
    disabled,
    onClick,
    buttonRef,
    describedBy,
  }: {
    id: string;
    label: string;
    busyLabel?: string;
    variant?: ButtonVariant;
    disabled?: boolean;
    onClick: () => void;
    buttonRef: Ref<HTMLButtonElement>;
    describedBy?: string;
  }) => (
    <Button
      aria-describedby={describedBy}
      // Not `disabled` while busy: the pressed button would lose the focus.
      aria-disabled={busy !== undefined || undefined}
      disabled={disabled}
      onClick={() => busy === undefined && onClick()}
      ref={buttonRef}
      variant={variant}
      width="full"
    >
      {busy === id ? (
        <span className="inline-flex items-center gap-2">
          {/* The colour of the label: the Spinner's own grey can hardly be seen on a primary button. */}
          <Spinner aria-hidden className="text-current" size="sm" />
          {busyLabel ?? label}
        </span>
      ) : (
        label
      )}
    </Button>
  );

  const above = (id: string) => (
    <>
      {message?.action === id ? message.content : null}
      {bar.slow && busy === id ? (
        <div role="status">
          <InlineNote>{t('panel.slow')}</InlineNote>
        </div>
      ) : null}
    </>
  );

  const content = !actions.length ? message?.content : asked?.question ? (
    <div aria-labelledby={questionId} className="grid gap-2" role="group">
      <Typography as="p" className="m-0 text-content-primary" id={questionId} variant="body-md">
        {asked.question.text}
      </Typography>
      {above(asked.id)}
      {button({
        id: asked.id,
        label: asked.question.confirm,
        busyLabel: asked.busyLabel,
        variant: 'destructive',
        onClick: () => {
          bar.press(asked.id);
          asked.onPress();
        },
        buttonRef: null,
      })}
      {/* Its place is that of the button that opened the question. */}
      {button({
        id: '',
        label: asked.question.keep,
        variant: 'secondary',
        onClick: bar.keep,
        buttonRef: safeRef,
        describedBy: questionId,
      })}
    </div>
  ) : (
    // One grid for all of them, so that a button that changes its width is still the same button.
    <div className="grid grid-cols-2 gap-2">
      {rowsOf(actions).map((row) => (
        <Fragment key={row[0]!.id}>
          {row.map((action) => (
            <div className="col-span-2 grid gap-2 empty:hidden" key={`above-${action.id}`}>
              {above(action.id)}
            </div>
          ))}
          {row.map((action) => (
            <div className={row.length === 1 ? 'col-span-2' : undefined} key={action.id}>
              {button({
                ...action,
                describedBy: action.reason ? `${questionId}-${action.id}` : undefined,
                onClick: () => {
                  if (action.question) {
                    bar.ask(action.id);
                  } else {
                    bar.press(action.id);
                    action.onPress();
                  }
                },
                buttonRef: bar.button(action.id),
              })}
            </div>
          ))}
          {row.map((action) =>
            action.reason ? (
              <div className="col-span-2" key={`reason-${action.id}`}>
                <InlineNote id={`${questionId}-${action.id}`}>{action.reason}</InlineNote>
              </div>
            ) : null,
          )}
        </Fragment>
      ))}
    </div>
  );

  // Stays also without actions: it is what sends the focus on when the pressed button has gone.
  return (
    <div onClickCapture={bar.onClickCapture} ref={barRef}>
      {!stacked ? (
        actions.length || message ? <div className="border-t border-border-subtle p-4">{content}</div> : null
      ) : actions.length || message ? (
        <>
          <div aria-hidden style={{ height }} />
          <div
            className="fixed inset-x-0 bottom-0 z-20 border-t border-border-subtle bg-surface px-4 pt-4 pb-[calc(1rem+env(safe-area-inset-bottom))]"
            ref={setFixed}
          >
            {content}
          </div>
        </>
      ) : null}
    </div>
  );
}
