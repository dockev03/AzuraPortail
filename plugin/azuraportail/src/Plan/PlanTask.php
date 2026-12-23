<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Sync\Task\AbstractTask;
use Throwable;

/** Chaque minute : fige les rattachements, retire de la file ce qui est périmé, purge les vieux plans. */
final class PlanTask extends AbstractTask
{
    public static function getSchedulePattern(): string
    {
        return self::SCHEDULE_EVERY_MINUTE;
    }

    public function run(bool $force = false): void
    {
        $store = new PlanStore($this->em->getConnection());
        foreach ($store->stations() as $stationId) {
            try {
                $store->resolvePlays($stationId);
                $removed = $store->removeExpired($stationId, gmdate('Y-m-d H:i:s'));
                if ($removed > 0) {
                    $this->logger->info('Portail : sons périmés retirés de la file.', ['station' => $stationId, 'count' => $removed]);
                }
                $store->purge($stationId);
            } catch (Throwable $e) {
                $this->logger->error('Portail : entretien du plan impossible.', ['station' => $stationId, 'exception' => $e]);
            }
        }
    }
}
