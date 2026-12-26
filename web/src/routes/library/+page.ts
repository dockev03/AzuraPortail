import { librarySession } from '#lib/guard.ts';
import { categories, filtersFrom, library } from '#lib/library.ts';

export async function load({ url }) {
  await librarySession();
  const filters = filtersFrom(url.searchParams);
  const [list, all] = await Promise.all([library(filters), categories()]);
  return { filters, library: list, categories: all };
}
