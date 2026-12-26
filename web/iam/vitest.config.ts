import { defineConfig } from 'vitest/config';

export default defineConfig({
  test: { include: ['{admin,architecture,login,shared}/**/*.test.{ts,tsx}'] },
});
