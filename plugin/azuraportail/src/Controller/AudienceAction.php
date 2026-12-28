<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

use App\Controller\SingleActionInterface;
use App\Http\Response;
use App\Http\ServerRequest;
use Doctrine\DBAL\Connection;
use InvalidArgumentException;
use Plugin\AzuraPortail\Audience\AudienceSettings;
use Plugin\AzuraPortail\Audience\AudienceSummary;
use Plugin\AzuraPortail\Audience\AudienceWindows;
use Psr\Http\Message\ResponseInterface;

/** Totaux d'écoute sur des périodes (PIL-06). Lecture seule : `POST` pour la liste des périodes. */
final class AudienceAction implements SingleActionInterface
{
    public function __construct(private readonly Connection $db)
    {
    }

    public function __invoke(ServerRequest $request, Response $response, array $params): ResponseInterface
    {
        try {
            $windows = AudienceWindows::parse(
                RequestBody::read($request->getBody(), AudienceWindows::MAX_BYTES)
            );
        } catch (InvalidArgumentException $e) {
            return $response->withStatus(400)->withJson(['code' => 'invalid_windows', 'message' => $e->getMessage()]);
        }

        // Hors de ce réglage, AzuraCast vide la table : répondre zéro serait un mensonge.
        $settings = AudienceSettings::read($this->db);
        if ($settings['level'] !== AudienceSettings::ALL) {
            return $response->withStatus(409)->withJson([
                'code' => 'audience_disabled',
                'message' => 'Le réglage « analytics » d\'AzuraCast doit être « all ».',
            ]);
        }

        $stationId = $request->getStation()->id;
        // Secondes calculées sans passer par le fuseau de la connexion : AzuraCast écrit en UTC.
        $rows = $this->db->iterateAssociative(
            "SELECT MD5(CONCAT(listener_ip, ' ', listener_user_agent)) AS listener,
                    TIMESTAMPDIFF(SECOND, '1970-01-01', timestamp_start) AS started,
                    TIMESTAMPDIFF(SECOND, '1970-01-01', timestamp_end) AS ended,
                    device_client, device_is_browser, device_is_mobile, device_is_bot, device_os_family,
                    location_country, location_region, location_city
             FROM listener
             WHERE station_id = :station AND timestamp_start < :to
             AND (timestamp_end IS NULL OR timestamp_end >= :from)
             AND listener_user_agent <> :recorder
             ORDER BY timestamp_start, id",
            [
                'station' => $stationId,
                'from' => gmdate('Y-m-d H:i:s', $windows[0][0]),
                'to' => gmdate('Y-m-d H:i:s', $windows[count($windows) - 1][1]),
                'recorder' => AudienceSummary::RECORDER_AGENT,
            ]
        );
        $summary = new AudienceSummary($windows);
        foreach ($rows as $row) {
            $summary->add($row);
        }

        $since = $this->db->fetchOne(
            "SELECT DATE_FORMAT(MIN(timestamp_start), '%Y-%m-%dT%H:%i:%sZ') FROM listener WHERE station_id = :station",
            ['station' => $stationId]
        );
        return $response->withJson([
            'keepDays' => $settings['keepDays'],
            'since' => $since ?: null,
            ...$summary->result(),
        ]);
    }
}
