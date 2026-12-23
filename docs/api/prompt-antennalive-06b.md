# Prompt : liaison AntennaLive (étape 06b)

À coller dans une session sur le dépôt AntennaLive, une fois l'étape 02c terminée. Joindre le contrat OpenAPI à jour.

---
Tu travailles sur AntennaLive. Lis `AGENTS.md` et applique sa méthode : plan court d'abord, puis attends mon accord.

**Objectif.** Relier AntennaLive à AzuraPortail, hébergé à distance. AntennaLive est le client : HTTPS sortant, aucun port ouvert.

**Périmètre**
1. Réglage **Outils → Intégrations → Portail** : adresse, code d'association, état, dissociation. Jeton protégé par DPAPI, comme les autres.
2. Lecture du plan sur 48 h toutes les 15 s (`ETag`) et copie locale des sons, contrôlés par `sha256`.
3. Écrans pub proposés dans le conducteur à leur heure, groupés et verrouillés, avec les heures fixes existantes (CON-14, CON-18).
4. Envoi des passages, écrit dans la même transaction que `play_log`, repris après coupure, comme OAD-10.
5. Envoi de l'état du direct au changement et toutes les 15 s.

**Contraintes**
- Connecteur distinct de celui d'OnAir-Desk, qui n'accepte que des adresses privées. Ne pas assouplir cette règle existante.
- Certificat public validé normalement, aucune option pour l'ignorer.
- Rien sur le thread audio. Portail injoignable = voyant et mode dégradé, aucun effet sur l'antenne.
- Une répétition (CON-26) n'envoie rien.
- Aucun paquet NuGet sans accord.

**Critères d'acceptation**
- Internet coupé 2 h : les écrans déjà copiés passent, puis les passages remontent une seule fois.
- Son dont l'empreinte est fausse : jamais jouable, signalé.
- Élément retiré du plan pendant sa lecture : la lecture va à son terme.
- Horloge du PC décalée : avertissement clair.
- Tests contre le simulateur du portail.

**Contrat** : fichier OpenAPI joint. Il fait foi ; signale toute incohérence au lieu de l'interpréter.
---
