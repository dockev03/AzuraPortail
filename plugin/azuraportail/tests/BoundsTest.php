<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use InvalidArgumentException;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Audience\AudienceWindows;
use Plugin\AzuraPortail\Controller\RequestBody;
use Plugin\AzuraPortail\Plan\Delivery;
use Plugin\AzuraPortail\Plan\PlanDocument;
use Plugin\AzuraPortail\Plan\PlanException;
use RuntimeException;

final class BoundsTest extends TestCase
{
    /** @return iterable<string, array{int, list<string>, bool}> */
    public static function plans(): iterable
    {
        yield 'à la limite des éléments' => [PlanDocument::MAX_ITEMS, ['a'], true];
        yield 'trop d\'éléments' => [PlanDocument::MAX_ITEMS + 1, ['a'], false];
        yield 'à la limite des médias' => [1, array_fill(0, PlanDocument::MAX_MEDIA, 'a'), true];
        yield 'trop de médias' => [1, array_fill(0, PlanDocument::MAX_MEDIA + 1, 'a'), false];
        yield 'identifiant trop long' => [1, [str_repeat('a', PlanDocument::MAX_MEDIA_ID + 1)], false];
    }

    /** @param list<string> $media */
    #[DataProvider('plans')]
    public function testAPlanIsBounded(int $count, array $media, bool $accepted): void
    {
        $items = [];
        for ($i = 0; $i < $count; $i++) {
            $items[] = [
                'id' => sprintf('00000000-0000-0000-0000-%012d', $i), 'kind' => 'segment', 'mode' => 'soft',
                'dueAt' => '2026-06-10T12:00:00Z', 'windowEnd' => '2026-06-10T12:30:00Z', 'priority' => 0,
                'media' => $media,
            ];
        }
        $json = json_encode([
            'version' => 1, 'revision' => 1, 'from' => '2026-06-10T00:00:00Z', 'to' => '2026-06-12T00:00:00Z',
            'items' => $items,
        ], JSON_THROW_ON_ERROR);

        if (!$accepted) {
            $this->expectException(PlanException::class);
        }
        self::assertCount($count, PlanDocument::parse($json)->items);
    }

    public function testAnOversizedBodyIsRefused(): void
    {
        $this->expectException(PlanException::class);
        PlanDocument::parse(str_repeat(' ', PlanDocument::MAX_BYTES + 1));
    }

    public function testAnOversizedAudienceBodyIsRefused(): void
    {
        $this->expectException(InvalidArgumentException::class);
        $this->expectExceptionMessage('volumineux');
        AudienceWindows::parse(str_repeat(' ', AudienceWindows::MAX_BYTES + 1));
    }

    public function testABodyIsReadUpToTheLimitOnly(): void
    {
        $stream = new class () {
            private int $left = 1000;

            public function isSeekable(): bool
            {
                return false;
            }

            public function eof(): bool
            {
                return $this->left === 0;
            }

            public function read(int $length): string
            {
                $size = min($length, $this->left, 7);
                $this->left -= $size;
                return str_repeat('a', $size);
            }
        };

        self::assertSame(101, strlen(RequestBody::read($stream, 100)));
    }

    public function testASoundWhoseAnswerIsLostCountsAsSent(): void
    {
        $delivery = new Delivery();

        try {
            $delivery->send(['a', 'b', 'c'], static function (string $track): void {
                if ($track === 'b') {
                    throw new RuntimeException('Réponse perdue.');
                }
            });
            self::fail('L\'échec devait remonter.');
        } catch (RuntimeException) {
            self::assertSame([3], $delivery->unsent([1, 2, 3]));
        }
    }
}
