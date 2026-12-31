import manifest from '../package.json';
import type { ImportGraph } from './importGraph';

/**
 * Which way the code of `web/iam` may depend. docs/development/iam-frontend.md explains the reasons.
 * A new direction between features is a decision: it is added here, in the change that needs it.
 */
const screens: Record<string, readonly string[]> = {
  access: [],
  applications: ['roles'],
  events: [],
  profile: [],
  roles: ['access'],
  users: ['access', 'events'],
};

/** The same for read models. Screens may use every read model, so only these can come to a cycle. */
const readModels: Record<string, readonly string[]> = {
  access: ['users'],
  applications: [],
  events: [],
  roles: [],
  users: ['events'],
};

/** All a read model needs apart from other read models: requests, their cache and who may ask. */
const readModelNeeds = [
  '@tanstack/react-query',
  'react',
  'admin/made-up.ts',
  'admin/shared/api/http.ts',
  'admin/shared/api/pages.ts',
  'admin/shared/api/scope.ts',
  'admin/shared/rights.ts',
];

/** The two files that put the features together: which page is where, and all their texts. */
const composition = ['admin/app/messages.ts', 'admin/app/router.tsx'];

const REQUESTS = 'admin/shared/api/http.ts';

interface Place {
  feature: string;
  readModel: boolean;
  /** The path within the feature or its read model. */
  path: string;
}

function placeOf(file: string): Place | undefined {
  const [, feature, readModel, path] = /^admin\/features\/([^/]+)\/(read-model\/)?(.+)$/.exec(file) ?? [];

  return feature && path ? { feature, readModel: readModel !== undefined, path } : undefined;
}

/** The parts of the graph that the report and the cycles are about: a feature and its read model are two. */
export function partOf(file: string): string | undefined {
  const place = placeOf(file);

  return place && (place.readModel ? `${place.feature}/read-model` : place.feature);
}

/** Everywhere code can be. Anything else would be code that no rule is about. */
const places = [
  /^admin\/(app|shared)\//,
  /^admin\/features\/[^/]+\//,
  /^admin\/made-up\.ts$/,
  /^architecture\//,
  /^login\//,
  /^shared\//,
  /^(live|vite\.config|vite\.login\.config|vitest\.config)\.ts$/,
  /^eslint\.config\.js$/,
];

/** Code that runs in the browser. The rest configures and checks it. */
const isApplication = (file: string) => /^(admin|login|shared)\//.test(file);

const isFile = (target: string) => target.includes('/') && !target.startsWith('@');

/** Why this import is not allowed. */
function refusal(file: string, target: string): string | undefined {
  if (!isApplication(file)) {
    return undefined;
  }
  const from = placeOf(file);
  const to = placeOf(target);

  if (target.includes('/test-support/') || /\.test\.tsx?$/.test(target)) {
    return 'only tests use what is made for them';
  }
  if (from?.readModel) {
    if (to && !to.readModel) {
      return 'a read model does not know screens, dialogs or operations';
    }
    if (!to && !readModelNeeds.includes(target)) {
      return 'a read model only reads: nothing about how the data looks belongs to it';
    }
  }
  if (target === '@nevo/http-client' && file !== REQUESTS) {
    return 'only shared/api/http.ts makes the client of IAM';
  }
  if (!isFile(target)) {
    return target in manifest.dependencies
      ? undefined
      : 'it is neither a path nor a dependency in package.json';
  }

  const [area = ''] = file.split('/');
  if (!target.startsWith(`${area}/`) && !target.startsWith('shared/')) {
    return 'the login pages and the console share only `shared/`';
  }
  if (file.startsWith('admin/shared/') && /^admin\/(?!shared\/)/.test(target)) {
    return 'shared code does not know what uses it';
  }
  if (file === 'admin/made-up.ts' && /^admin\/(?!shared\/)/.test(target)) {
    return 'made-up data is given what it needs, it does not ask features for it';
  }
  if (from && target.startsWith('admin/app/')) {
    return 'a feature does not know the application around it';
  }
  if (from && target === REQUESTS && from.path !== 'api.ts') {
    return 'a feature sends its requests from `api.ts`';
  }
  if (!to || composition.includes(file)) {
    return undefined;
  }

  const own = from?.feature === to.feature;
  if (to.path !== 'index.ts' && !(own && from.readModel === to.readModel)) {
    if (to.readModel) {
      return 'a read model is used by way of its `index.ts`';
    }
    if (!own) {
      return 'another feature is used by way of its `index.ts` or its read model';
    }
  }
  if (from && !own) {
    const allowed = from.readModel ? readModels : to.readModel ? undefined : screens;
    if (allowed && !allowed[from.feature]?.includes(to.feature)) {
      return 'this direction is not on the list in architecture/rules.ts';
    }
  }

  return undefined;
}

/** What breaks the rules, one line for each import. */
export const violationsOf = (graph: ImportGraph): string[] =>
  [...graph].flatMap(([file, imports]) => {
    const wrong = [
      ...(places.some((place) => place.test(file)) ? [] : [`${file}: no rule is about this place`]),
      ...(placeOf(file)?.readModel && file.endsWith('.tsx')
        ? [`${file}: a read model has no components`]
        : []),
    ];

    return [
      ...wrong,
      ...imports.flatMap((target) => {
        const reason = refusal(file, target);

        return reason ? [`${file} → ${target}: ${reason}`] : [];
      }),
    ];
  });

/** Whether a read model does more than read. The name of a method is not an import, so its code is looked at. */
export const writes = (code: string) =>
  /\bhttp\s*\.\s*(?!get\b)\w+|\bhttp\s*\[|\buseMutation\b|\bsetQueryData\b/.test(code);
