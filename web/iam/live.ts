import { execSync } from 'node:child_process';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import type { Plugin } from 'vite';

/**
 * Live mode: this application runs on the Nevo UI *sources* of a nevo-specflow checkout, so an edit
 * there hot-reloads here. Without NEVO_UI_REPO the installed tarball is used and this does nothing.
 */
export function nevoUiLive(repository: string | undefined): Plugin | undefined {
  if (!repository) {
    return undefined;
  }

  const packages = path.resolve(repository, 'packages').replaceAll('\\', '/');
  const ui = `${packages}/nevo-ui`;
  const generateTokens = () =>
    execSync('pnpm generate:tokens', { cwd: ui, stdio: ['ignore', 'ignore', 'inherit'] });

  // styles.css of the package is compiled; its source also needs the font files by path.
  const styles = path.resolve(import.meta.dirname, '.live/styles.css').replaceAll('\\', '/');
  const fonts = readFileSync(`${ui}/src/design-system/fonts.css`, 'utf8').replaceAll(
    '@fontsource-variable/inter/files/',
    `/@fs/${ui}/node_modules/@fontsource-variable/inter/files/`,
  );
  mkdirSync(path.dirname(styles), { recursive: true });
  writeFileSync(styles, `@import '${ui}/src/design-system.css';\n${fonts}`);

  return {
    name: 'nevo-ui-live',
    config: () => ({
      cacheDir: 'node_modules/.vite-live',
      resolve: {
        // Radix, React Aria and the application must share one React.
        dedupe: ['react', 'react-dom'],
        alias: [
          { find: '@nevo/ui/styles.css', replacement: styles },
          { find: '@nevo/ui/theme.css', replacement: `${ui}/src/theme.css` },
          ...['nevo-ui', 'figma-core', 'figma-capture', 'http-client'].flatMap((directory) =>
            sourceAliases(`${packages}/${directory}`),
          ),
        ],
      },
      server: { fs: { allow: [import.meta.dirname, repository] } },
    }),
    configureServer(server) {
      generateTokens();
      const sources = ['themes.ts', 'appearances.ts', 'brand.ts', 'designTokens.ts'].map((file) =>
        path.resolve(ui, 'src/design-system', file),
      );
      server.watcher.add(sources);
      server.watcher.on('change', (file) => {
        if (sources.includes(path.resolve(file))) {
          generateTokens();
        }
      });
    },
  };
}

/** Every JavaScript export of a package, pointed at the source file it is built from. */
function sourceAliases(directory: string) {
  const { name, exports } = JSON.parse(readFileSync(`${directory}/package.json`, 'utf8')) as {
    name: string;
    exports: Record<string, string | { import?: string; default?: string }>;
  };

  return Object.entries(exports).flatMap(([entry, target]) => {
    const built = typeof target === 'string' ? target : (target.import ?? target.default ?? '');
    if (!built.endsWith('.js')) {
      return [];
    }

    return [
      {
        find: new RegExp(`^${name}${entry.slice(1)}$`),
        replacement: `${directory}/${built.replace('./dist/', 'src/').replace(/\.js$/, '')}`,
      },
    ];
  });
}
