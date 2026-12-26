import { librarySession } from '#lib/guard.ts';
import { categories } from '#lib/library.ts';
import { playlists } from '#lib/playlists.ts';

export async function load() {
  await librarySession();
  const [list, all] = await Promise.all([playlists(), categories()]);
  return { playlists: list, categories: all };
}
