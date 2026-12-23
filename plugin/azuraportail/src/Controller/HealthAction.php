<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

use App\Controller\SingleActionInterface;
use App\Http\Response;
use App\Http\ServerRequest;
use App\Version;
use Doctrine\DBAL\Connection;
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
        return $response->withJson([
            'pluginVersion' => Plugin::VERSION,
            'azuracastVersion' => $this->version->getVersion(),
            'planRevision' => $this->planRevision(),
            'capabilities' => Plugin::CAPABILITIES,
        ]);
    }

    private function planRevision(): int
    {
        try {
            $value = $this->db->fetchOne("SELECT value FROM portail_state WHERE name = 'plan_revision'");
            return $value === false ? 0 : (int)$value;
        } catch (Throwable) {
            // Migrations pas encore passées : la santé reste lisible.
            return 0;
        }
    }
}
