<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Migration;

use App\Entity\Migration\AbstractMigration;
use Doctrine\DBAL\Schema\Schema;

final class Version20261223200000 extends AbstractMigration
{
    public function getDescription(): string
    {
        return 'Portail : éléments du plan et rattachement à la file de l\'AutoDJ.';
    }

    public function up(Schema $schema): void
    {
        $this->addSql('CREATE TABLE portail_plan_item (station_id INT NOT NULL, id CHAR(36) NOT NULL, kind VARCHAR(16) NOT NULL, due_at DATETIME NOT NULL, window_end DATETIME NOT NULL, mode VARCHAR(16) NOT NULL, priority INT NOT NULL, media LONGTEXT NOT NULL, INDEX idx_portail_item_due (station_id, due_at), PRIMARY KEY(station_id, id)) DEFAULT CHARACTER SET utf8mb4 COLLATE `utf8mb4_unicode_ci` ENGINE = InnoDB');
        // Pas de clé étrangère vers AzuraCast : ses lignes de file sont purgées, le rattachement reste.
        $this->addSql('CREATE TABLE portail_plan_queue (queue_id INT NOT NULL, station_id INT NOT NULL, item_id CHAR(36) NOT NULL, position INT NOT NULL, history_id INT DEFAULT NULL, INDEX idx_portail_queue_item (station_id, item_id), UNIQUE INDEX uniq_portail_queue_history (history_id), PRIMARY KEY(queue_id)) DEFAULT CHARACTER SET utf8mb4 COLLATE `utf8mb4_unicode_ci` ENGINE = InnoDB');
    }

    public function down(Schema $schema): void
    {
        $this->addSql('DROP TABLE portail_plan_queue');
        $this->addSql('DROP TABLE portail_plan_item');
    }
}
