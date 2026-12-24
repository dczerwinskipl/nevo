import { Icon, Tooltip, TooltipContent, TooltipProvider, TooltipTrigger } from '@nevo/ui';
import { Copy } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useCopy } from './notify';

/** The start of a GUID tells two of them apart. Any other id is short already. */
export const shortId = (id: string) => (/^[0-9a-f]{8}-[0-9a-f-]{27}$/i.test(id) ? id.slice(0, 8) : id);

/** An id nobody reads: its start, the whole of it on hover and in the message after copying it. */
export function ShortId({ id }: { id: string }) {
  const { t } = useTranslation();
  const copy = useCopy();

  return (
    <TooltipProvider>
      <Tooltip>
        <TooltipTrigger
          aria-label={t('copyId', { id })}
          className="relative inline-flex cursor-pointer items-center gap-1 rounded-control text-body-sm text-content-secondary tabular-nums outline-none after:absolute after:-inset-2 hover:text-content-primary focus-visible:outline-2 focus-visible:outline-focus-ring"
          type="button"
          onClick={() => void copy(id, id)}
        >
          {shortId(id)}
          <Icon name={Copy} size="sm" />
        </TooltipTrigger>
        <TooltipContent>{id}</TooltipContent>
      </Tooltip>
    </TooltipProvider>
  );
}
