import { clocks } from '#lib/clocks.ts';
import { librarySession } from '#lib/guard.ts';
import { categories } from '#lib/library.ts';

export async function load() {
  await librarySession();
  const [all, groups] = await Promise.all([clocks(), categories()]);
  return { clocks: all, categories: groups };
}
