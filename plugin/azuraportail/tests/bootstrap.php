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

namespace App\Doctrine {
    interface ReloadableEntityManagerInterface
    {
        public function getConnection(): \Doctrine\DBAL\Connection;
        public function getRepository(string $class): object;
        public function persist(object $entity): void;
        public function flush(): void;
        public function detach(object $entity): void;
        public function isOpen(): bool;
    }
}

namespace App\Entity {
    class Station
    {
        public int $id = 1;
        public object $media_storage_location;
    }

    class StationMedia
    {
    }

    class StationQueue
    {
        public ?int $id = null;
        public string $song_id = 'titre';

        public static function fromMedia(Station $station, StationMedia $media): self
        {
            return new self();
        }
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
