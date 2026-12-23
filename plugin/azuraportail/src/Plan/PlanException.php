<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use RuntimeException;

/** Refus décrit par le contrat : statut HTTP, `code` stable, médias en cause. */
final class PlanException extends RuntimeException
{
    /** @param list<string> $media */
    public function __construct(
        public readonly int $status,
        public readonly string $errorCode,
        string $message,
        public readonly array $media = [],
    ) {
        parent::__construct($message);
    }

    /** @return array<string, mixed> */
    public function toArray(): array
    {
        $body = ['code' => $this->errorCode, 'message' => $this->getMessage()];
        return $this->media === [] ? $body : $body + ['media' => $this->media];
    }
}
