<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

use App\Controller\SingleActionInterface;
use App\Http\Response;
use App\Http\ServerRequest;
use Doctrine\DBAL\Connection;
use Plugin\AzuraPortail\Plan\PlanException;
use Plugin\AzuraPortail\Plan\PlanStore;
use Psr\Http\Message\ResponseInterface;

final class DeletePlanItemAction implements SingleActionInterface
{
    public function __construct(private readonly Connection $db)
    {
    }

    public function __invoke(ServerRequest $request, Response $response, array $params): ResponseInterface
    {
        try {
            (new PlanStore($this->db))->deleteItem($request->getStation()->id, strtolower((string)$params['id']));
        } catch (PlanException $e) {
            return $response->withStatus($e->status)->withJson($e->toArray());
        }
        return $response->withStatus(204);
    }
}
