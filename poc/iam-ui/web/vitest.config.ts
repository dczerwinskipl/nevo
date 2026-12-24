import { defineConfig } from 'vitest/config';

export default defineConfig({ test: { include: ['{admin,login,shared}/**/*.test.ts'] } });
