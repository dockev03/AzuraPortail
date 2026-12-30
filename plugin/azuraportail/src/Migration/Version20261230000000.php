<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Migration;

use App\Entity\Migration\AbstractMigration;
use Doctrine\DBAL\Schema\Schema;

final class Version20261230000000 extends AbstractMigration
{
    public function getDescription(): string
    {
        return 'Portail : coupures d\'une émission enregistrée.';
    }

    public function up(Schema $schema): void
    {
        $this->addSql('ALTER TABLE portail_plan_item ADD breaks TEXT DEFAULT NULL');
    }

    public function down(Schema $schema): void
    {
        $this->addSql('ALTER TABLE portail_plan_item DROP breaks');
    }
}
