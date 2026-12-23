export const choices = ['auto', 'light', 'dark'] as const;

/** Vide : celle de la station. Le choix reste dans ce navigateur. */
export type Choice = (typeof choices)[number] | '';

const key = 'appearance';

export function currentAppearance(): Choice {
  const value = document.documentElement.dataset.appearance;
  return choices.find((choice) => choice === value) ?? '';
}

export function chooseAppearance(choice: Choice) {
  if (choice) document.documentElement.dataset.appearance = choice;
  else delete document.documentElement.dataset.appearance;
  try {
    if (choice) localStorage.setItem(key, choice);
    else localStorage.removeItem(key);
  } catch {
    // Stockage refusé : le choix vaut jusqu'au rechargement.
  }
}

/** Recharge la feuille de la station après un enregistrement. */
export function reloadTheme() {
  const link = document.getElementById('station-theme');
  if (link instanceof HTMLLinkElement) link.href = `/api/theme.css?t=${Date.now()}`;
}
