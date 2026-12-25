import type { AdPlacement, PlacementReason, PlannedBreak } from '#lib/api.ts';

/** Motifs du plus fréquent au moins fréquent. */
export const reasonsOf = ({ reasons }: AdPlacement) =>
  (Object.entries(reasons) as [PlacementReason, number][])
    .filter(([, count]) => count > 0)
    .sort(([a, x], [b, y]) => y - x || a.localeCompare(b));

type Spot = PlannedBreak['spots'][number];

/** Sorti de l’écran, par l’automate ou à la main. */
export const isWithdrawn = (spot: Spot) =>
  spot.status === 'cancelled' || spot.status === 'excluded';

/** Sans spot, ni l’écran ni ses jingles ne passent. */
export const isAired = (screen: PlannedBreak) => screen.spots.some((spot) => !isWithdrawn(spot));

export const seconds = (ms: number) => Math.round(ms / 1000);
