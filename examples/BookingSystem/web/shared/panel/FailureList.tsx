import { Alert, Button, Typography } from '@nevo/ui';
import { useId } from 'react';
import { flushSync } from 'react-dom';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../hotel';
import { useFailures, type ToldFailure } from './failures';

/** After "Close" the focus stays in the page: on the message that takes the place, otherwise on the heading. */
function focusAfterClose(next: number | undefined) {
  const button = document.querySelector<HTMLElement>(`[data-failure="${next}"] button`);
  const heading = button ? null : document.querySelector<HTMLElement>('[data-workspace-active="true"] h1');
  if (heading) {
    heading.tabIndex = -1;
  }
  (button ?? heading)?.focus();
}

function Failure({ failure, onClose }: { failure: ToldFailure; onClose: () => void }) {
  const { t } = useTranslation();
  const { hotelId } = useHotel();
  const about = useId();

  return (
    <Alert
      actions={
        // Several messages have the same button: the description says which one it closes.
        <Button aria-describedby={about} onClick={onClose} size="sm" variant="secondary">
          {t('dismiss')}
        </Button>
      }
      className="min-w-0 break-words"
      data-failure={failure.id}
      title={failure.title}
      tone="danger"
    >
      <div id={about}>
        <Typography as="p" className="m-0" variant="body-sm">
          {failure.subject}
        </Typography>
        {failure.hotel && failure.hotel.id !== hotelId ? (
          <Typography as="p" className="m-0" variant="body-sm">
            {failure.hotel.name}
          </Typography>
        ) : null}
      </div>
    </Alert>
  );
}

/** The failures of actions whose panels were left, above the list of the place where the user is. */
export function FailureList() {
  const { told, close } = useFailures();

  return told.length ? (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-2">
      {told.map((failure, index) => (
        <Failure
          failure={failure}
          key={failure.id}
          onClose={() => {
            flushSync(() => close(failure.id));
            focusAfterClose(told[index + 1]?.id);
          }}
        />
      ))}
    </div>
  ) : null;
}
