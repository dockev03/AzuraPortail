/* global document, localStorage */
// Chargé avant l'affichage : le choix de la personne s'applique sans clignotement.
// Fichier à part, jamais en ligne dans la page, pour rester compatible avec une CSP stricte.
try {
  const choice = localStorage.getItem('appearance');
  if (choice === 'light' || choice === 'dark' || choice === 'auto') {
    document.documentElement.dataset.appearance = choice;
  }
} catch {
  // Stockage refusé par le navigateur : l'apparence de la station s'applique.
}
