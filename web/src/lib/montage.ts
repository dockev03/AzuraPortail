import type { MontageComment, MontageTask, SoundVersion } from '#lib/api.ts';

/** Les versions qu'on écoute et commente : le brut, puis les rendus dans l'ordre. */
export const commentable = (task: Pick<MontageTask, 'source' | 'delivered'>): SoundVersion[] =>
  task.source ? [task.source, ...task.delivered] : [];

/** Rang d'un rendu, à partir de 1 ; 0 pour le brut ; -1 pour une version qui n'est plus là. */
export const rankOf = (task: Pick<MontageTask, 'source' | 'delivered'>, versionId: string) =>
  commentable(task).findIndex((version) => version.id === versionId);

/** Celles de la version écoutée d'abord, dans l'ordre du son ; les autres gardent le leur. */
export function sortComments(comments: MontageComment[], versionId: string) {
  const here = comments
    .filter((comment) => comment.versionId === versionId)
    .toSorted((a, b) => (a.positionMs ?? -1) - (b.positionMs ?? -1));
  return { here, elsewhere: comments.filter((comment) => comment.versionId !== versionId) };
}

/** Places des remarques sur la forme d'onde, en pour cent. */
export const markers = (comments: MontageComment[], version: SoundVersion) =>
  comments.flatMap((comment) =>
    comment.versionId === version.id && comment.positionMs !== null && version.durationMs
      ? [Math.min(100, (comment.positionMs / version.durationMs) * 100)]
      : []
  );
