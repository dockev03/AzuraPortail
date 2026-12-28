<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

use App\Controller\SingleActionInterface;
use App\Http\Response;
use App\Http\ServerRequest;
use Doctrine\DBAL\Connection;
use Plugin\AzuraPortail\Plan\PlanDocument;
use Plugin\AzuraPortail\Plan\PlanException;
use Plugin\AzuraPortail\Plan\PlanStore;
use Psr\Http\Message\ResponseInterface;

final class PutPlanAction implements SingleActionInterface
{
    public function __construct(private readonly Connection $db)
    {
    }

    public function __invoke(ServerRequest $request, Response $response, array $params): ResponseInterface
    {
        try {
            $plan = PlanDocument::parse(
                RequestBody::read($request->getBody(), PlanDocument::MAX_BYTES)
            );
            (new PlanStore($this->db))->replace($request->getStation()->id, $plan);
        } catch (PlanException $e) {
            return $response->withStatus($e->status)->withJson($e->toArray());
        }
        return $response->withStatus(204);
    }
}
