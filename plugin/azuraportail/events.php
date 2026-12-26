<?php

declare(strict_types=1);

use App\CallableEventDispatcherInterface;
use App\Event;
use Plugin\AzuraPortail\Plan\QueueListener;
use Plugin\AzuraPortail\Plan\VoiceTrackConfiguration;
use Plugin\AzuraPortail\Plugin;

// AzuraCast ne charge pas l'espace de noms Plugin\ : le plugin porte son propre chargeur.
spl_autoload_register(static function (string $class): void {
    $prefix = 'Plugin\\AzuraPortail\\';
    if (!str_starts_with($class, $prefix)) {
        return;
    }
    $file = __DIR__ . '/src/' . str_replace('\\', '/', substr($class, strlen($prefix))) . '.php';
    if (is_file($file)) {
        require $file;
    }
});

return static function (CallableEventDispatcherInterface $dispatcher): void {
    $dispatcher->addListener(Event\BuildPermissions::class, [Plugin::class, 'buildPermissions']);
    $dispatcher->addListener(Event\BuildRoutes::class, [Plugin::class, 'buildRoutes']);
    $dispatcher->addListener(Event\BuildMigrationConfigurationArray::class, [Plugin::class, 'buildMigrations']);
    $dispatcher->addListener(Event\GetSyncTasks::class, [Plugin::class, 'buildSyncTasks']);
    $dispatcher->addCallableListener(Event\Radio\WriteLiquidsoapConfiguration::class, VoiceTrackConfiguration::class, 'source', 24);
    $dispatcher->addCallableListener(Event\Radio\WriteLiquidsoapConfiguration::class, VoiceTrackConfiguration::class, 'live', 19);
    // Avant les demandes d'auditeurs (5) et le choix de l'AutoDJ (0).
    $dispatcher->addCallableListener(Event\Radio\BuildQueue::class, QueueListener::class, 'onBuildQueue', 10);
    // Après les annotations d'AzuraCast (20 à 5), avant l'envoi à Liquidsoap (-10).
    $dispatcher->addCallableListener(Event\Radio\AnnotateNextSong::class, QueueListener::class, 'onAnnotate', 0);
};
