export const userTabs = ['details', 'access', 'credentials'] as const;

export type UserTab = (typeof userTabs)[number];
