import { Alert, IconButton, Typography } from '@nevo/ui';
import { X } from 'lucide-react';
import { useId, useRef } from 'react';
import { flushSync } from 'react-dom';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../hotel';
import { useFailures, type ToldFailure } from './failures';
import { useShowNewFailure } from './useShowNewFailure';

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
    <Alert className="relative min-w-0 break-words pr-14" data-failure={failure.id} title={failure.title} tone="danger">
      {/* `Alert` of Nevo UI cannot be closed, and its `actions` go under the text in a narrow one. Until it has a
          dismiss of its own (https://github.com/dczerwinskipl/nevo-specflow/issues/587), the cross is placed in the
          corner here. Several messages have the same button: the description says which one it closes. */}
      <IconButton
        aria-describedby={about}
        aria-label={t('dismiss')}
        className="absolute top-0.5 right-2"
        icon={X}
        onClick={onClose}
      />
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
  const messages = useRef<HTMLDivElement>(null);
  useShowNewFailure(messages);

  return told.length ? (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-2" ref={messages}>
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
