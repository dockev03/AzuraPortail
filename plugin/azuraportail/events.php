<?php

declare(strict_types=1);

use App\CallableEventDispatcherInterface;
use App\Event;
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
};
