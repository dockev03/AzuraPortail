# Prompt : réécouter l'archive de l'antenne dans AntennaLive (étape 08e)

À coller dans une session sur le dépôt AntennaLive, avec deux fichiers joints : `docs/api/studio-v1.openapi.json` et `docs/api/studio-v1.md`. Le portail sert ces routes depuis l'étape 08e.

---
Tu travailles sur AntennaLive. Lis `AGENTS.md` et applique sa méthode : plan court d'abord, puis attends mon accord. La fenêtre « Réécouter » lit aujourd'hui le tampon antenne local. Elle doit aussi lire l'archive de l'antenne gardée par le portail, pour un passage plus ancien ou diffusé en H24, par exemple pour trancher un litige de jeu.

**Contrat.** Les fichiers joints remplacent la copie de `docs/api/`. L'OpenAPI fait foi. Nouveauté : `GET /archive` et `GET /archive/audio`. La version reste 1. Signale toute incohérence au lieu de l'interpréter.

**Attendu**
- Le tampon local reste la source par défaut : il marche sans Internet et sans retard. L'archive sert quand la période demandée n'y est plus, ou à la demande. Dire clairement à l'écran d'où vient le son.
- Portail injoignable, lent ou en erreur : la fenêtre le dit, le tampon local reste utilisable, l'antenne n'est jamais touchée.
- Ouverture : `GET /archive` sans paramètre donne `oldest` et `newest`. Archive vide : les deux sont nuls. Ne proposer que ce qui est entre les deux.
- Frise : demander `from` et `to` par tranche d'une heure au plus. `spans` est lisible, `gaps` se montre avec sa cause. Un trou `fallback` a du son mais ce n'est pas l'antenne : le signaler à l'écoute. Une cause inconnue s'affiche comme un trou.
- Écoute : `GET /archive/audio` sur une période entièrement contenue dans un seul `span`, avec `Range` pour se déplacer. Garder les mêmes `from` et `to` pendant toute l'écoute : chaque nouvelle période ajoute une ligne au journal d'audit.
- 409 `archive_gap` : relire `/archive` et dire que ce son n'est plus disponible.
- Instants en UTC avec `Z` dans les requêtes, affichés à l'heure de la station, changements d'heure compris.
- Aucune copie durable : le son de l'archive reste en mémoire ou dans un fichier temporaire effacé à la fermeture.
