<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Doctrine\ReloadableEntityManagerInterface;
use App\Event\Radio\AnnotateNextSong;
use App\Event\Radio\BuildQueue;
use DateTimeImmutable;
use DateTimeZone;
use Psr\Log\LoggerInterface;
use Throwable;

/**
 * Insertion souple dans la file de l'AutoDJ. L'antenne d'abord : toute exception est journalisée et
 * AzuraCast choisit alors son titre comme d'habitude.
 */
final class QueueListener
{
    public function __construct(
        private readonly ReloadableEntityManagerInterface $em,
        private readonly LoggerInterface $logger,
    ) {
    }

    public function onBuildQueue(BuildQueue $event): void
    {
        if ($event->isInterrupting()) {
            return; // Heure stricte : StrictTask.
        }

        try {
            $this->insertDue($event);
        } catch (Throwable $e) {
            $this->logger->error('Portail : insertion impossible, l\'AutoDJ continue seul.', ['exception' => $e]);
        }
    }

    /**
     * Les sons du plan sont joués en entier, sans fondu : un spot n'est jamais rogné par le suivant. Un titre
     * d'horloge ou d'enchaînement est de la musique : il garde les fondus et les repères d'AzuraCast.
     * Annotés ainsi, AutoCue ne les mesure pas : le gain vers sa cible est posé ici.
     */
    public function onAnnotate(AnnotateNextSong $event): void
    {
        try {
            $queueId = $event->getQueue()?->id;
            $media = $event->getMedia();
            if ($queueId === null || $media === null) {
                return;
            }
            if ((new PlanStore($this->em->getConnection()))->isMusic($queueId) !== false) {
                return;
            }
            $event->addAnnotations([
                'azuracast_autocue' => true,
                'autocue_cue_in' => 0.0,
                'autocue_cue_out' => $media->length,
                'autocue_fade_in' => 0.0,
                'autocue_fade_out' => 0.0,
                'autocue_start_next' => $media->length,
            ]);
            $gain = PlanGain::annotation(
                $event->getStation()->backend_config->enable_auto_cue,
                $media->path,
                $media->extra_metadata->toArray()['amplify'] ?? null
            );
            if ($gain !== null) {
                $event->addAnnotations(['liq_amplify' => $gain]);
            }
        } catch (Throwable $e) {
            $this->logger->error('Portail : annotation impossible, fondu par défaut.', ['exception' => $e]);
        }
    }

    private function insertDue(BuildQueue $event): void
    {
        $at = DateTimeImmutable::createFromInterface($event->getExpectedPlayTime())
            ->setTimezone(new DateTimeZone('UTC'))
            ->format('Y-m-d H:i:s');
        $store = new PlanStore($this->em->getConnection());
        if ($store->isHeldByShow($event->getStation()->id, $at, gmdate('Y-m-d H:i:s'))) {
            return; // ShowTask place les écrans et chroniques entre les sons de l'émission.
        }
        $rows = (new ItemQueuer($this->em, $this->logger))
            ->insertDue($event->getStation(), $at, PlanItem::SOFT, $event->getLastPlayedSongId());
        if ($rows !== []) {
            $event->setNextSongs($rows);
        }
    }
}
