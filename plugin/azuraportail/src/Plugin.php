<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail;

use App\Event;
use App\Middleware;
use Slim\Routing\RouteCollectorProxy;

/**
 * Points d'entrée du plugin. Les routes utilisent des classes (jamais des fonctions anonymes) :
 * AzuraCast met ses routes en cache et une fonction anonyme n'y survit pas.
 */
final class Plugin
{
    public const VERSION = '0.11.0';
    public const PERMISSION = 'manage portail playout';
    /** Versions d'AzuraCast sur lesquelles le plugin est testé. */
    public const TESTED_AZURACAST = ['0.24.3'];
    /** Capacités annoncées par `health`. */
    public const CAPABILITIES = ['plan', 'plays', 'strict', 'items', 'queue', 'audience'];

    public static function buildPermissions(Event\BuildPermissions $event): void
    {
        $permissions = $event->getPermissions();
        $permissions['station'][self::PERMISSION] = 'Manage Portail Playout';
        $event->setPermissions($permissions);
    }

    public static function buildRoutes(Event\BuildRoutes $event): void
    {
        $event->getApp()->group(
            '/api/station/{station_id}/portail',
            function (RouteCollectorProxy $group): void {
                $group->get('/health', Controller\HealthAction::class)
                    ->setName('api:portail:health');
                $group->put('/plan', Controller\PutPlanAction::class)
                    ->setName('api:portail:plan');
                $group->put('/plan/items/{id}', Controller\PutPlanItemAction::class)
                    ->setName('api:portail:plan:item');
                $group->delete('/plan/items/{id}', Controller\DeletePlanItemAction::class);
                $group->get('/queue', Controller\QueueAction::class)
                    ->setName('api:portail:queue');
                $group->get('/plays', Controller\PlaysAction::class)
                    ->setName('api:portail:plays');
                $group->post('/audience', Controller\AudienceAction::class)
                    ->setName('api:portail:audience');
            }
        )->add(new Middleware\Permissions(self::PERMISSION, true))
            ->add(Middleware\RequireStation::class)
            ->add(Middleware\GetStation::class)
            ->add(Middleware\Module\Api::class)
            ->add(Middleware\Auth\ApiAuth::class)
            ->add(Middleware\InjectSession::class);
    }

    public static function buildMigrations(Event\BuildMigrationConfigurationArray $event): void
    {
        $configuration = $event->getMigrationConfigurations();
        $configuration['migrations_paths']['Plugin\AzuraPortail\Migration'] = __DIR__ . '/Migration';
        $event->setMigrationConfigurations($configuration);
    }

    public static function buildSyncTasks(Event\GetSyncTasks $event): void
    {
        $event->addTask(Plan\StrictTask::class);
        $event->addTask(Plan\PlanTask::class);
        $event->addTask(Plan\VoiceTrackTask::class);
        $event->addTask(Plan\ShowTask::class);
    }
}
