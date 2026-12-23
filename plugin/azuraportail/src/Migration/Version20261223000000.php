<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Migration;

use App\Entity\Migration\AbstractMigration;
use Doctrine\DBAL\Schema\Schema;

final class Version20261223000000 extends AbstractMigration
{
    public function getDescription(): string
    {
        return 'Portail : table d\'état du plugin (révision du plan).';
    }

    public function up(Schema $schema): void
    {
        $this->addSql('CREATE TABLE portail_state (name VARCHAR(64) NOT NULL, value VARCHAR(255) NOT NULL, PRIMARY KEY(name)) DEFAULT CHARACTER SET utf8mb4 COLLATE `utf8mb4_unicode_ci` ENGINE = InnoDB');
        $this->addSql("INSERT INTO portail_state (name, value) VALUES ('plan_revision', '0')");
    }

    public function down(Schema $schema): void
    {
        $this->addSql('DROP TABLE portail_state');
    }
}
