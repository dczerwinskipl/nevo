import { Copy } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useCopy } from '../../../shared/notify';
import { Act } from '../../../shared/page/Section';

export function CopyAction({ name, text }: { name: string; text: string }) {
  const { t } = useTranslation();
  const copy = useCopy();

  return (
    <Act leadingIcon={Copy} onClick={() => void copy(name, text)}>
      {t('copy')}
    </Act>
  );
}
