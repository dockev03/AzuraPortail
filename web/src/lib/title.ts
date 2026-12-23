/** Titre d'onglet : « Page · Nom de la station ». */
export const pageTitle = (station: string, page?: string) =>
  page ? `${page} · ${station}` : station;
