import {
  Button,
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  Typography,
} from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { useCopy } from '../../shared/notify';

export interface NewSecret {
  clientId: string;
  secret: string | null;
}

/** The one time a secret can be read. */
export function SecretDialog({ onClose, secret }: { onClose: () => void; secret: string }) {
  const { t } = useTranslation();
  const copy = useCopy();

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent labels={{ close: t('close') }}>
        <DialogHeader>
          <DialogTitle>{t('client.secret')}</DialogTitle>
          <DialogDescription>{t('newSecret.description')}</DialogDescription>
        </DialogHeader>
        <DialogBody>
          <Typography className="[overflow-wrap:anywhere]" variant="body-md">
            {secret}
          </Typography>
        </DialogBody>
        <DialogFooter>
          <Button variant="secondary" onClick={onClose}>
            {t('newSecret.done')}
          </Button>
          <Button onClick={() => void copy(t('client.secret'), secret)}>{t('copy')}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
