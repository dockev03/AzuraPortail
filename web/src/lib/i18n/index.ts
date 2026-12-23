import fr from './fr.json';

export type MessageKey = keyof typeof fr;

export function t(key: MessageKey): string {
  return fr[key];
}

/** Traduit le `code` d'un ProblemDetails de l'API. */
export function errorMessage(code: string | undefined): string {
  const key = `errors.${code}`;
  return Object.hasOwn(fr, key) ? fr[key as MessageKey] : fr['errors.unexpected_error'];
}
