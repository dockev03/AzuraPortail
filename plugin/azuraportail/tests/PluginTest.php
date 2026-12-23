<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use App\Event\BuildMigrationConfigurationArray;
use App\Event\BuildPermissions;
use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Plugin;

final class PluginTest extends TestCase
{
    public function testAjouteLaPermissionDeStationSansToucherAuxAutres(): void
    {
        $event = new BuildPermissions(['global' => ['administer all' => 'x'], 'station' => ['view station management' => 'y']]);
        Plugin::buildPermissions($event);

        $permissions = $event->getPermissions();
        self::assertSame('manage portail playout', Plugin::PERMISSION);
        self::assertArrayHasKey('manage portail playout', $permissions['station']);
        self::assertArrayHasKey('view station management', $permissions['station']);
        self::assertSame(['administer all' => 'x'], $permissions['global']);
    }

    public function testAjouteLeDossierDeMigrationsSansRetirerCeluiDAzuraCast(): void
    {
        $event = new BuildMigrationConfigurationArray(['migrations_paths' => ['App\Entity\Migration' => '/core']]);
        Plugin::buildMigrations($event);

        $paths = $event->getMigrationConfigurations()['migrations_paths'];
        self::assertSame('/core', $paths['App\Entity\Migration']);
        self::assertDirectoryExists($paths['Plugin\AzuraPortail\Migration']);
    }

    public function testToutesLesTablesDeMigrationPortentLePrefixePortail(): void
    {
        foreach (glob(__DIR__ . '/../src/Migration/*.php') as $file) {
            $sql = file_get_contents($file);
            preg_match_all('/(?:CREATE|DROP|ALTER) TABLE (?:IF (?:NOT )?EXISTS )?`?(\w+)/i', $sql, $m);
            foreach ($m[1] as $table) {
                self::assertStringStartsWith('portail_', $table, basename($file));
            }
        }
    }
}
