export interface Subject {
  kind: string;
  id: string;
}

export interface Scope {
  dimensions: Record<string, { values: string[] | null; unrestricted: boolean }>;
}
