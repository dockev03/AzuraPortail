<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

use App\Controller\SingleActionInterface;
use App\Http\Response;
use App\Http\ServerRequest;
use App\Version;
use Doctrine\DBAL\Connection;
use Plugin\AzuraPortail\Audience\AudienceSettings;
use Plugin\AzuraPortail\Plan\PlanStore;
use Plugin\AzuraPortail\Plugin;
use Psr\Http\Message\ResponseInterface;
use Throwable;

final class HealthAction implements SingleActionInterface
{
    public function __construct(
        private readonly Version $version,
        private readonly Connection $db,
    ) {
    }

    public function __invoke(ServerRequest $request, Response $response, array $params): ResponseInterface
    {
        $station = $request->getStation();
        $version = $this->version->getVersion();
        $capabilities = Plugin::CAPABILITIES;
        if (in_array($version, Plugin::TESTED_AZURACAST, true) && $station->supportsAutoDjQueue()) {
            array_push($capabilities, 'voice_track', 'voice_chain', 'show', 'recorded_show');
        }
        return $response->withJson([
            'pluginVersion' => Plugin::VERSION,
            'azuracastVersion' => $version,
            'planRevision' => $this->planRevision($station->id),
            'capabilities' => $capabilities,
            // Un repère saisi coupe AutoCue pour ce titre : le portail doit le savoir (MUS-06).
            'autoCue' => $station->backend_config->enable_auto_cue,
            // Sans « all », AzuraCast efface les écoutes : la supervision doit le voir (PIL-06).
            'audience' => AudienceSettings::read($this->db),
            'shows' => $this->shows($station->id),
        ]);
    }

    /** @return list<array{itemId: string, state: string}> émissions préparées, de la veille au lendemain */
    private function shows(int $stationId): array
    {
        try {
            return (new PlanStore($this->db))->showStates($stationId);
        } catch (Throwable) {
            return [];
        }
    }

    private function planRevision(int $stationId): int
    {
        try {
            return (new PlanStore($this->db))->revision($stationId);
        } catch (Throwable) {
            // Migrations pas encore passées : la santé reste lisible.
            return 0;
        }
    }
}
