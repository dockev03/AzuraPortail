<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use App\Doctrine\ReloadableEntityManagerInterface;
use App\Entity\Station;
use App\Entity\StationMedia;
use Doctrine\DBAL\Connection;
use Plugin\AzuraPortail\Plan\ItemQueuer;
use Psr\Log\NullLogger;
use RuntimeException;

final class ItemQueuerTest extends MariaDbCase
{
    public function testAFailedWriteLeavesAUsableEntityManager(): void
    {
        $this->addItem('segment');
        $em = new class ($this->db) implements ReloadableEntityManagerInterface {
            private bool $isOpen = true;

            public function __construct(private readonly Connection $db)
            {
            }

            public function getConnection(): Connection
            {
                return $this->db;
            }

            public function getRepository(string $class): object
            {
                return new class () {
                    public function findOneBy(array $criteria): StationMedia
                    {
                        return new StationMedia();
                    }
                };
            }

            public function persist(object $entity): void
            {
            }

            // Comme Doctrine : un échec d'écriture ferme le gestionnaire.
            public function flush(): void
            {
                $this->isOpen = false;
                throw new RuntimeException('Écriture impossible.');
            }

            public function detach(object $entity): void
            {
            }

            public function isOpen(): bool
            {
                return $this->isOpen;
            }

            public function open(): void
            {
                $this->isOpen = true;
            }
        };
        $station = new Station();
        $station->media_storage_location = (object)[];

        try {
            (new ItemQueuer($em, new NullLogger()))->insertDue($station, '2026-06-10 12:10:00', 'soft', null);
            self::fail('L\'échec devait remonter.');
        } catch (RuntimeException) {
            self::assertTrue($em->isOpen());
        }
    }
}
