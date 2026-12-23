import { branding } from '#lib/station.ts';

export const ssr = false;
export const prerender = false;

export async function load() {
  return { branding: await branding() };
}
