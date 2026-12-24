import { useCanGoBack, useRouter } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import type { Parent } from './Trail';

/** Back is the page the reader came from. A page opened by its address has none and goes to its parent. */
export function useBack({ name, onOpen }: Parent): { label: string; onBack: () => void } {
  const { t } = useTranslation();
  const router = useRouter();

  return useCanGoBack()
    ? { label: t('back'), onBack: () => router.history.back() }
    : { label: t('backTo', { name }), onBack: onOpen };
}
