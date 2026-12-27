-- Volumes d'une station après trois ans, pour la mesure de charge. BASE JETABLE SEULEMENT.
-- Préalable : migrate, create-admin, et le mot de passe de l'admin choisi (son empreinte est recopiée).
\set ON_ERROR_STOP on
BEGIN;

-- 60 comptes sans OTP : charge1..charge60@example.test
INSERT INTO app_user (id, station_id, email, name, password_hash, is_active, email_digest, created_at, updated_at)
SELECT gen_random_uuid(), s.id, 'charge' || n || '@example.test', 'Charge ' || n, a.password_hash, true,
       a.email_digest, now(), now()
FROM generate_series(1, 60) n, station s, (SELECT password_hash, email_digest FROM app_user LIMIT 1) a;

INSERT INTO show (id, station_id, name, kind, is_active, review_mode, created_at, updated_at)
SELECT gen_random_uuid(), s.id, 'Émission ' || n, CASE WHEN n <= 15 THEN 'program' ELSE 'segment' END, true,
       'review', now(), now()
FROM generate_series(1, 30) n, station s;

CREATE TEMP TABLE shows AS SELECT id, row_number() OVER (ORDER BY id) - 1 AS n FROM show;
CREATE TEMP TABLE users AS
  SELECT id, row_number() OVER (ORDER BY id) - 1 AS n FROM app_user WHERE email LIKE 'charge%';

-- Chacun anime une émission ; un sur six est aussi programmateur musical.
INSERT INTO role_grant (id, station_id, user_id, role, show_id, created_at, updated_at)
SELECT gen_random_uuid(), s.id, u.id, 'host', sh.id, now(), now()
FROM users u JOIN shows sh ON sh.n = u.n % 30, station s;
INSERT INTO role_grant (id, station_id, user_id, role, show_id, created_at, updated_at)
SELECT gen_random_uuid(), s.id, u.id, 'music_programmer', NULL, now(), now()
FROM users u, station s WHERE u.n % 6 = 0;

-- Grille publiée : 8 créneaux par jour.
INSERT INTO schedule_version (id, station_id, status, revision, author_id, number, published_at, created_at, updated_at)
SELECT gen_random_uuid(), s.id, 'published', 1, (SELECT id FROM app_user ORDER BY created_at LIMIT 1), 1, now(),
       now(), now()
FROM station s;
INSERT INTO template_slot (id, station_id, version_id, key, day, time, duration_minutes, kind, show_id,
                           created_at, updated_at)
SELECT gen_random_uuid(), v.station_id, v.id, gen_random_uuid(), d, make_time(6 + 2 * h, 0, 0), 120, 'live', sh.id,
       now(), now()
FROM schedule_version v, generate_series(0, 6) d, generate_series(0, 7) h
JOIN LATERAL (SELECT id FROM shows WHERE n = (d * 8 + h) % 30) sh ON true;

-- 20 000 titres.
INSERT INTO track (id, station_id, azuracast_id, media_ref, path, title, artist, album, genre, isrc, length_ms, size,
                   tags, edited_fields, search_text, playlist_ids, folder_playlist_ids, created_at, updated_at)
SELECT gen_random_uuid(), s.id, n, 'ref' || n, 'musique/' || n || '.mp3', 'Titre ' || n, 'Artiste ' || (n % 2000),
       'Album ' || (n % 3000), 'Genre ' || (n % 20), '', 180000 + n % 60000, 5000000, '{}', '{}',
       'titre ' || n || ' artiste ' || (n % 2000), '{}', '{}', now(), now()
FROM generate_series(1, 20000) n, station s;

-- 5 000 sons d'émission, 2 000 spots, 2 jingles.
CREATE TEMP TABLE sounds AS
  SELECT gen_random_uuid() AS id, gen_random_uuid() AS version_id, n,
         CASE WHEN n <= 5000 THEN 'segment' WHEN n <= 7000 THEN 'spot' ELSE 'jingle' END AS kind
  FROM generate_series(1, 7002) n;
INSERT INTO audio_asset (id, station_id, owner_id, show_id, kind, title, status, duration_ms, created_at, updated_at)
SELECT a.id, s.id, u.id, CASE WHEN a.kind = 'segment' THEN sh.id END, a.kind, 'Son ' || a.n, 'ready', 30000,
       now() - (a.n || ' hours')::interval, now()
FROM sounds a JOIN users u ON u.n = a.n % 60 JOIN shows sh ON sh.n = a.n % 30, station s;
INSERT INTO audio_version (id, asset_id, number, origin, file_id, original_name, size_bytes, format, duration_ms,
                           is_clipped, was_retained, created_at, updated_at)
SELECT version_id, id, 1, 'upload', gen_random_uuid(), n || '.mp3', 500000, 'mp3', 30000, false, true, now(), now()
FROM sounds;
UPDATE audio_asset a SET current_version_id = s.version_id FROM sounds s WHERE s.id = a.id;

-- Publicité : 100 annonceurs, 200 campagnes dont 30 en cours, deux spots chacune.
INSERT INTO advertiser (id, station_id, name, sector, created_at, updated_at)
SELECT gen_random_uuid(), s.id, 'Annonceur ' || n, 'other', now(), now() FROM generate_series(1, 100) n, station s;
CREATE TEMP TABLE adv AS SELECT id, row_number() OVER (ORDER BY id) - 1 AS n FROM advertiser;
CREATE TEMP TABLE camp AS SELECT gen_random_uuid() AS id, n FROM generate_series(1, 200) n;
INSERT INTO campaign (id, station_id, advertiser_id, name, start_date, end_date, planned_airings, priority, status,
                      revision, submitted_by_id, approved_by_id, approved_at, created_by_id, created_at, updated_at)
SELECT c.id, s.id, adv.id, 'Campagne ' || c.n,
       CASE WHEN c.n <= 30 THEN current_date - 7 ELSE current_date - 400 END,
       CASE WHEN c.n <= 30 THEN current_date + 60 ELSE current_date - 300 END,
       200, 5, CASE WHEN c.n <= 30 THEN 'approved' ELSE 'cancelled' END, 1, a.id, a.id, now(), a.id, now(), now()
FROM camp c JOIN adv ON adv.n = c.n % 100, station s,
     (SELECT id FROM app_user ORDER BY created_at LIMIT 1) a;
INSERT INTO campaign_window (id, campaign_id, days, start, "end", weight, created_at, updated_at)
SELECT gen_random_uuid(), id, 127, '06:00', '22:00', 1, now(), now() FROM camp;
INSERT INTO spot (id, station_id, campaign_id, audio_asset_id, weight, status, submitted_by_id, approved_version_id,
                  decided_at, created_at, updated_at)
SELECT gen_random_uuid(), s.id, c.id, so.id, 1, 'approved', a.owner_id, so.version_id, now(), now(), now()
FROM camp c JOIN generate_series(0, 1) i ON true
JOIN sounds so ON so.n = 5000 + c.n * 2 - i JOIN audio_asset a ON a.id = so.id, station s;

-- 12 écrans par jour.
INSERT INTO ad_break_template (id, station_id, name, days, time, mode, tolerance_minutes, max_seconds,
                               opening_jingle_id, closing_jingle_id, is_active, created_at, updated_at)
SELECT gen_random_uuid(), s.id, 'Écran ' || h, 127, make_time(h, 15, 0), 'soft', 15, 240,
       (SELECT id FROM sounds WHERE n = 7001), (SELECT id FROM sounds WHERE n = 7002), true, now(), now()
FROM generate_series(7, 18) h, station s;

-- 700 000 passages et 3 millions de relevés d'auditeurs sur trois ans.
INSERT INTO play (id, station_id, event_id, origin, started_at, ended_at, media_ref, title, artist, live,
                  created_at, updated_at)
SELECT gen_random_uuid(), s.id, 'charge-' || n, 'h24', t, t + interval '3 minutes', 'ref' || (n % 20000 + 1),
       'Titre ' || (n % 20000 + 1), 'Artiste ' || (n % 2000), false, t, t
FROM generate_series(1, 700000) n, station s,
     LATERAL (SELECT now() - interval '10 minutes' - (n * interval '135 seconds') AS t) x;
INSERT INTO listener_sample (id, station_id, at, listeners, is_live, is_recorder_listening, created_at, updated_at)
SELECT gen_random_uuid(), s.id, t, 20 + n % 180, false, false, t, t
FROM generate_series(1, 3000000) n, station s,
     LATERAL (SELECT now() - interval '10 minutes' - (n * interval '31 seconds') AS t) x;

INSERT INTO audit_log (id, station_id, at, actor_id, actor_name, action, object_type, object_label)
SELECT gen_random_uuid(), s.id, now() - (n * interval '10 minutes'), NULL, 'Charge', 'segment.submitted', 'segment',
       'Ligne ' || n
FROM generate_series(1, 50000) n, station s;

COMMIT;
ANALYZE;
