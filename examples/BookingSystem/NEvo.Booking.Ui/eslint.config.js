import { defineConfig, globalIgnores } from 'eslint/config';
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';

// Correctness only, no format rules. Every rule of React Hooks is an error.
const hooks = reactHooks.configs.flat['recommended-latest'];
const asNever = 'Do not assert to `never`: give the value its type.';
const asUnknown = 'Do not assert through `unknown`: give the value its type.';

export default defineConfig(
  globalIgnores(['dist']),
  tseslint.configs.recommended,
  {
    files: ['**/*.{ts,tsx}'],
    plugins: hooks.plugins,
    rules: Object.fromEntries(Object.keys(hooks.rules).map((rule) => [rule, 'error'])),
  },
  {
    // The application code. Tests may hand over made-up shapes.
    files: ['**/*.{ts,tsx}'],
    ignores: ['**/*.test.{ts,tsx}', '**/test-support/**'],
    rules: {
      'no-restricted-syntax': [
        'error',
        { selector: ':matches(TSAsExpression, TSTypeAssertion) > TSNeverKeyword', message: asNever },
        {
          selector: ':matches(TSAsExpression, TSTypeAssertion) > :matches(TSAsExpression, TSTypeAssertion)[typeAnnotation.type="TSUnknownKeyword"]',
          message: asUnknown,
        },
      ],
    },
  },
);
