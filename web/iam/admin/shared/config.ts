/** What the host of the console says about IAM, in `config.json` next to the page. */
export interface Config {
  authority: string;
  /** The console itself, as IAM knows it. */
  clientId: string;
  /** The management API: the identity host and, below it, the path where the host has mapped that API. */
  apiAddress: string;
}

let config: Config | undefined;

/** Once, before anything else: without it the console does not know where IAM is. */
export async function loadConfig(): Promise<void> {
  const response = await fetch(new URL('config.json', document.baseURI));
  if (!response.ok) {
    throw new Error(`The configuration of the console is not available (${response.status}).`);
  }
  const answer = (await response.json()) as { authority?: string | null; clientId: string; apiBasePath?: string };
  // Absent when the identity host itself serves the console.
  const authority = (answer.authority ?? location.origin).replace(/\/$/, '');
  config = {
    authority,
    clientId: answer.clientId,
    // A host that says nothing about the path has the API where `MapNevoIam` puts it by default.
    apiAddress: authority + (answer.apiBasePath ?? '/iam').replace(/\/+$/, ''),
  };
}

export function currentConfig(): Config {
  if (!config) {
    throw new Error('The configuration is not loaded.');
  }

  return config;
}
