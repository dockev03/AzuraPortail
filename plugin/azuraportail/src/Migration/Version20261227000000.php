<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Migration;

use App\Entity\Migration\AbstractMigration;
use Doctrine\DBAL\Schema\Schema;

final class Version20261227000000 extends AbstractMigration
{
    public function getDescription(): string
    {
        return 'Portail : calage d\'un enchaînement superposé.';
    }

    public function up(Schema $schema): void
    {
        $this->addSql('ALTER TABLE portail_plan_item ADD mix VARCHAR(32) DEFAULT NULL');
    }

    public function down(Schema $schema): void
    {
        $this->addSql('ALTER TABLE portail_plan_item DROP mix');
    }
}
