<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use Doctrine\DBAL\Connection;
use Doctrine\DBAL\DriverManager;
use PHPUnit\Framework\TestCase;

/**
 * Essais sur un vrai MariaDB, désigné par `TEST_MARIADB_HOST` (compte `root`, sans mot de passe).
 * Sans lui, ils sont sautés ; la CI le fournit.
 */
abstract class MariaDbCase extends TestCase
{
    protected Connection $db;
    private string $name;

    protected function setUp(): void
    {
        $host = getenv('TEST_MARIADB_HOST');
        if ($host === false || $host === '') {
            self::markTestSkipped('TEST_MARIADB_HOST absent.');
        }
        $port = (int)(getenv('TEST_MARIADB_PORT') ?: 3306);
        $server = ['driver' => 'pdo_mysql', 'host' => $host, 'port' => $port, 'user' => 'root', 'password' => ''];
        $this->name = 'test_' . bin2hex(random_bytes(8));
        DriverManager::getConnection($server)->executeStatement("CREATE DATABASE {$this->name}");
        $this->db = DriverManager::getConnection($server + ['dbname' => $this->name]);
        // Les seules colonnes d'AzuraCast lues par ces essais, puis les tables des migrations du plugin.
        foreach ([
            'CREATE TABLE station_streamer_broadcasts (station_id INT NOT NULL,
                timestamp_start DATETIME(6) NOT NULL, timestamp_end DATETIME(6) DEFAULT NULL)',
            'CREATE TABLE station_queue (id INT AUTO_INCREMENT PRIMARY KEY, sent_to_autodj TINYINT NOT NULL,
                is_played TINYINT NOT NULL, timestamp_played DATETIME(6) DEFAULT NULL)',
            'CREATE TABLE station (id INT NOT NULL PRIMARY KEY, is_streamer_live TINYINT NOT NULL,
                current_streamer_id INT DEFAULT NULL)',
            'INSERT INTO station (id, is_streamer_live) VALUES (1, 0)',
            'CREATE TABLE portail_state (name VARCHAR(64) NOT NULL PRIMARY KEY, value VARCHAR(255) NOT NULL)',
            'CREATE TABLE portail_plan_item (station_id INT NOT NULL, id CHAR(36) NOT NULL,
                kind VARCHAR(16) NOT NULL, due_at DATETIME NOT NULL, window_end DATETIME NOT NULL,
                mode VARCHAR(16) NOT NULL, priority INT NOT NULL, media LONGTEXT NOT NULL,
                mix VARCHAR(32) DEFAULT NULL, voices TEXT DEFAULT NULL, breaks TEXT DEFAULT NULL, show_state VARCHAR(16) DEFAULT NULL,
                show_state_at DATETIME DEFAULT NULL, PRIMARY KEY(station_id, id))',
            'CREATE TABLE portail_plan_queue (queue_id INT NOT NULL PRIMARY KEY, station_id INT NOT NULL,
                item_id CHAR(36) NOT NULL, position INT NOT NULL, history_id INT DEFAULT NULL)',
        ] as $statement) {
            $this->db->executeStatement($statement);
        }
    }

    protected function tearDown(): void
    {
        if (isset($this->db)) {
            $this->db->executeStatement("DROP DATABASE {$this->name}");
            $this->db->close();
        }
    }

    protected function addItem(string $kind, string $id = '11111111-1111-1111-1111-111111111111', string $mode = 'soft'): void
    {
        $this->db->insert('portail_plan_item', [
            'station_id' => 1,
            'id' => $id,
            'kind' => $kind,
            'due_at' => '2026-06-10 12:00:00',
            'window_end' => '2026-06-10 12:30:00',
            'mode' => $mode,
            'priority' => 0,
            'media' => '["a"]',
        ]);
    }
}
