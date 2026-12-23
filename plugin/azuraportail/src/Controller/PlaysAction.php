<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

use App\Controller\SingleActionInterface;
use App\Http\Response;
use App\Http\ServerRequest;
use Doctrine\DBAL\Connection;
use Plugin\AzuraPortail\Plan\PlanStore;
use Plugin\AzuraPortail\PlayPage;
use Psr\Http\Message\ResponseInterface;

final class PlaysAction implements SingleActionInterface
{
    public function __construct(private readonly Connection $db)
    {
    }

    public function __invoke(ServerRequest $request, Response $response, array $params): ResponseInterface
    {
        $query = $request->getQueryParams();
        $after = PlayPage::parseCursor(isset($query['after']) ? (string)$query['after'] : null);
        if ($after === null) {
            return $response->withStatus(400)->withJson([
                'code' => 'invalid_cursor',
                'message' => 'Le curseur `after` doit être un entier positif.',
            ]);
        }
        $limit = PlayPage::parseLimit(isset($query['limit']) ? (string)$query['limit'] : null);
        $stationId = $request->getStation()->id;

        (new PlanStore($this->db))->resolvePlays($stationId);

        $rows = $this->db->fetchAllAssociative(
            'SELECT h.id, h.timestamp_start, h.timestamp_end, h.unique_listeners, h.listeners_start,
                    h.streamer_id, m.unique_id AS media_unique_id,
                    l.item_id AS plan_item_id, l.position AS media_position,
                    (SELECT MIN(b.timestamp_start) FROM station_streamer_broadcasts b
                     WHERE b.station_id = h.station_id AND b.timestamp_start < h.timestamp_end
                     AND (b.timestamp_end IS NULL OR b.timestamp_end > h.timestamp_start)) AS live_start
             FROM song_history h
             LEFT JOIN station_media m ON m.id = h.media_id
             LEFT JOIN portail_plan_queue l ON l.history_id = h.id
             WHERE h.station_id = :station AND h.id > :after
             ORDER BY h.id ASC
             LIMIT ' . $limit,
            ['station' => $stationId, 'after' => $after]
        );

        $lastStationId = (int)$this->db->fetchOne(
            'SELECT COALESCE(MAX(id), 0) FROM song_history WHERE station_id = :station',
            ['station' => $stationId]
        );

        return $response->withJson(PlayPage::build($rows, $after, $lastStationId));
    }
}
