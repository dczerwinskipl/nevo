export const params = new URLSearchParams(location.search);
export const lang = params.get('lang') === 'en' ? 'en' : 'pl';
/** Mock copy, both languages next to each other. */
export const t = (pl: string, en: string) => (lang === 'en' ? en : pl);
