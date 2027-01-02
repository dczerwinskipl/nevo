import manifest from '../package.json';
import type { ImportGraph } from './importGraph';

/**
 * Which way the code of this front end may depend. docs/development/booking-frontend.md explains the reasons.
 * A new direction between features is a decision: it is added here, in the change that needs it.
 */
const screens: Record<string, readonly string[]> = {
  hotels: [],
  reservations: [],
  rooms: [],
};

/** The same for read models. Screens may use every read model, so only these can come to a cycle. */
const readModels: Record<string, readonly string[]> = {
  hotels: [],
  reservations: [],
  rooms: [],
};

/**
 * The same between the operations of one feature, by their folders: the list opens panels, the panel of an entity puts
 * the operations into its bar, and no operation knows another. Files directly in a feature know none of them.
 */
const operations: Record<string, Record<string, readonly string[]>> = {
  hotels: {
    list: ['details', 'add'],
    details: ['name', 'delete'],
  },
  reservations: {
    list: ['details', 'reserve', 'calendar'],
    details: ['confirm', 'cancel', 'withdraw-change', 'reserve-again', 'change-dates', 'calendar'],
    'change-dates': ['calendar'],
    reserve: ['calendar'],
  },
  rooms: {
    list: ['details', 'add'],
    details: ['change', 'take-out-of-use'],
  },
};

const folderOf = (path: string) => (path.includes('/') ? path.split('/')[0] : undefined);

/** All a read model needs apart from other read models: requests, their cache and who may ask. */
const readModelNeeds = [
  '@tanstack/react-query',
  'react',
  'shared/api/http.ts',
  'shared/api/pages.ts',
  'shared/api/answer.ts',
  'shared/rights.ts',
];

/** The two files that put the features together: which page is where, and all their texts. */
const composition = ['app/messages.ts', 'app/router.tsx'];

const REQUESTS = 'shared/api/http.ts';

interface Place {
  feature: string;
  readModel: boolean;
  /** The path within the feature or its read model. */
  path: string;
}

function placeOf(file: string): Place | undefined {
  const [, feature, readModel, path] = /^features\/([^/]+)\/(read-model\/)?(.+)$/.exec(file) ?? [];

  return feature && path ? { feature, readModel: readModel !== undefined, path } : undefined;
}

/** The parts of the graph that the report and the cycles are about: a feature and its read model are two. */
export function partOf(file: string): string | undefined {
  const place = placeOf(file);

  return place && (place.readModel ? `${place.feature}/read-model` : place.feature);
}

/** Everywhere code can be. Anything else would be code that no rule is about. */
const places = [
  /^(app|shared)\//,
  /^features\/[^/]+\//,
  /^architecture\//,
  /^test-support\//,
  /^(vite\.config|vitest\.config)\.ts$/,
  /^eslint\.config\.js$/,
];

/** Code that runs in the browser. The rest configures and checks it. */
const isApplication = (file: string) => /^(app|features|shared)\//.test(file);

const isFile = (target: string) => target.includes('/') && !target.startsWith('@');

/** Why this import is not allowed. */
function refusal(file: string, target: string): string | undefined {
  if (!isApplication(file)) {
    return undefined;
  }
  const from = placeOf(file);
  const to = placeOf(target);

  if (/\.test\.tsx?$|^test-support\//.test(target)) {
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
    return 'only shared/api/http.ts makes the client';
  }
  if (!isFile(target)) {
    return target in manifest.dependencies
      ? undefined
      : 'it is neither a path nor a dependency in package.json';
  }

  if (file.startsWith('shared/') && !target.startsWith('shared/')) {
    return 'shared code does not know what uses it';
  }
  if (from && target.startsWith('app/')) {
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
  if (own && from && !from.readModel && !to.readModel && from.path !== 'index.ts') {
    const source = folderOf(from.path);
    const goal = folderOf(to.path);
    if (goal !== undefined && goal !== source && !operations[to.feature]?.[source ?? '']?.includes(goal)) {
      return 'this direction between operations is not on the list in architecture/rules.ts';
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

/** What only one place may name. */
const OWNED = [
  {
    names: /\b(defineSecondaryStack|useSecondaryNavigation|useSecondaryStack|useSecondaryLeaveGuard|AppWorkspaceProvider)\b/,
    owner: /^shared\/panel\/nevo\//,
    reason: 'only shared/panel/nevo names the panel of Nevo UI',
  },
  {
    names: /\bsessionStorage\b/,
    owner: /^shared\/(step\/|session\.ts$)/,
    reason: 'only shared/step, and the sign-in, keep something in the tab',
  },
  {
    names: /\bnevoCode\b|\b(isHttpClientError|HttpClientError)\b|\berror\)?\??\.(status|response)\b/,
    owner: /^shared\/api\/answer\.ts$/,
    reason: 'only shared/api/answer.ts reads the status and the code of an answer',
  },
];

/** Why this code names what is not its own. Names are not imports, so the code is looked at, without its comments. */
export function namedElsewhere(file: string, code: string): string[] {
  if (!isApplication(file) || /\.test\.tsx?$/.test(file)) {
    return [];
  }
  const said = code.replace(/\/\*[\s\S]*?\*\/|(?<!:)\/\/.*$/gm, '');

  return OWNED.filter(({ names, owner }) => !owner.test(file) && names.test(said)).map(
    ({ reason }) => `${file}: ${reason}`,
  );
}

/** Whether a read model does more than read. The name of a method is not an import, so its code is looked at. */
export const writes = (code: string) =>
  /\bhttp\s*\.\s*(?!get\b)\w+|\bhttp\s*\[|\buseMutation\b|\bsetQueryData\b/.test(code);
