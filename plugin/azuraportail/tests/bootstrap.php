<?php

declare(strict_types=1);

// Doublures minimales des événements d'AzuraCast (les vrais sont exercés par tests/smoke.sh sur une instance).
namespace App\Event {
    final class BuildPermissions
    {
        public function __construct(private array $permissions) {}
        public function getPermissions(): array { return $this->permissions; }
        public function setPermissions(array $permissions): void { $this->permissions = $permissions; }
    }

    final class BuildMigrationConfigurationArray
    {
        public function __construct(private array $configurations, private string $baseDir = '/') {}
        public function getMigrationConfigurations(): array { return $this->configurations; }
        public function setMigrationConfigurations(array $configurations): void { $this->configurations = $configurations; }
    }
}

namespace {
    require __DIR__ . '/../vendor/autoload.php';

    spl_autoload_register(static function (string $class): void {
        $prefix = 'Plugin\\AzuraPortail\\';
        if (str_starts_with($class, $prefix) && !str_starts_with($class, $prefix . 'Tests\\')) {
            $file = __DIR__ . '/../src/' . str_replace('\\', '/', substr($class, strlen($prefix))) . '.php';
            if (is_file($file)) {
                require $file;
            }
        }
    });
}
