# Charge

Mesure de l'étape 12a, le 27/12/2026, sur une machine de 4 cœurs et 15 Go (API, worker, PostgreSQL 18 et simulateur AzuraCast ensemble). Elle ne vaut pas mesure sur le serveur cible.

## Volumes
Trois ans : 61 comptes, 30 émissions, 20 000 titres, 7 000 sons, 200 campagnes dont 30 en cours, 700 000 passages, 3 millions de relevés d'auditeurs. 30 personnes en même temps, grille publique à 50 appels par seconde, 1 studio.

L'historique d'audience archivé (PIL-06) n'est pas rempli : sa mesure ne dit rien.

## Résultats sur 2 minutes
| Famille | Seuil (p95) | Pire p95 mesuré |
|---|---|---|
| Lectures courantes | 300 ms | 159 ms (recherche de titres) |
| Grille publique | 300 ms | 22 ms |
| Plan du studio | 500 ms | 55 ms |
| Statistiques et listes lourdes | 2 s | 494 ms |
| Export CSV d'un an | 10 s | 2,1 s |

Aucune erreur. Placement publicitaire complet (1 944 spots, 324 écrans) : 1,4 s. Envoi du plan : moins de 1 s.

Les écritures n'ont pas été mesurées sous charge.

## Protéger l'antenne
Le portail partage le serveur d'AzuraCast (ADR-5). Trois protections, ajoutées après la première mesure :
- un seul relevé des titres construit à la fois, les autres attendent ;
- au plus 768 Mo de tas .NET par processus, posés dans l'image (`DOTNET_GCHeapHardLimit`) : au-delà, l'appel échoue au lieu de prendre la mémoire de l'antenne. 512 Mo ne suffisent pas à un relevé d'un an ;
- FFmpeg et FFprobe lancés en priorité basse.

| Mémoire de l'API | Avant | Après |
|---|---|---|
| 4 exports du relevé sur un an en même temps | 2,1 Go | environ 0,9 Go |
| Charge complète de 2 minutes | 1,1 Go | environ 0,9 Go |

Il reste à faire en 12e : limites de mémoire et de processeur des conteneurs dans le compose de production.

## Rejouer
Base **jetable** seulement : migrer, créer l'admin, choisir son mot de passe et activer l'OTP (garder le secret dans un fichier), puis :

```bash
psql -d <base> -f tools/LoadSimulator/seed.sql
dotnet run -c Release --project tools/LoadSimulator -- http://localhost:5080 <admin> <fichier-secret> <mot-de-passe> 120
```

Le code de sortie vaut 1 si un seuil est dépassé ou si un appel échoue.
