import { defineConfig } from 'vitest/config';

export default defineConfig({
  test: { include: ['{app,architecture,features,shared}/**/*.test.{ts,tsx}', '*.test.ts'] },
});
