<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

use App\Controller\SingleActionInterface;
use App\Http\Response;
use App\Http\ServerRequest;
use Doctrine\DBAL\Connection;
use Plugin\AzuraPortail\QueuePage;
use Psr\Http\Message\ResponseInterface;

/** File de l'AutoDJ, en lecture seule : évite de donner au portail le droit de diffusion d'AzuraCast. */
final class QueueAction implements SingleActionInterface
{
    public function __construct(private readonly Connection $db)
    {
    }

    public function __invoke(ServerRequest $request, Response $response, array $params): ResponseInterface
    {
        // Même ordre que la file d'AzuraCast : d'abord ce qui est déjà remis à Liquidsoap.
        $rows = $this->db->fetchAllAssociative(
            'SELECT q.timestamp_played, q.duration, q.title, q.artist, q.text, l.item_id AS plan_item_id
             FROM station_queue q
             LEFT JOIN portail_plan_queue l ON l.queue_id = q.id
             WHERE q.station_id = :station AND q.is_played = 0
             ORDER BY q.sent_to_autodj DESC, q.timestamp_cued ASC, q.id ASC
             LIMIT ' . QueuePage::MAX_ITEMS,
            ['station' => $request->getStation()->id]
        );

        return $response->withJson(QueuePage::build($rows));
    }
}
