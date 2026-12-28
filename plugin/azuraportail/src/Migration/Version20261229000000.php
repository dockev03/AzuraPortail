<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Migration;

use App\Entity\Migration\AbstractMigration;
use Doctrine\DBAL\Schema\Schema;

final class Version20261229000000 extends AbstractMigration
{
    public function getDescription(): string
    {
        return 'Portail : voix et état d\'une émission voice-trackée.';
    }

    public function up(Schema $schema): void
    {
        $this->addSql('ALTER TABLE portail_plan_item ADD voices TEXT DEFAULT NULL, ADD show_state VARCHAR(16) DEFAULT NULL, ADD show_state_at DATETIME DEFAULT NULL');
    }

    public function down(Schema $schema): void
    {
        $this->addSql('ALTER TABLE portail_plan_item DROP voices, DROP show_state, DROP show_state_at');
    }
}
