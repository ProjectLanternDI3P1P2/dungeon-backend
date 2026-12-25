# DungeonHub — contrat SignalR du gameplay Dungeon

> Contrat pour le client de jeu (squad front) et pour les services qui
> démarrent ou font avancer un run (Player, Combat). Référence :
> [ARCHITECTURE_DES_COMMUNICATIONS_MICROSERVICES.fr.md](ARCHITECTURE_DES_COMMUNICATIONS_MICROSERVICES.fr.md) §3.

Tout le déplacement d'un `DungeonRun` passe par le Hub SignalR `DungeonHub`.
L'ancien endpoint REST (`POST /api/v1/dungeon-runs/{runId}/moves`) est
**supprimé**. Le REST reste pour le reste : lecture de la carte par seed
(revalidée par `ETag`), lecture d'un run, création en développement, ouverture
d'un coffre et `boss-defeats` en attendant le gRPC Combat.

**Solo et multijoueur.** Un run a un roster verrouillé de 1 à 4 joueurs, transmis
par Player à `CreateDungeonRun`. Seuls ces joueurs rejoignent le groupe
`dungeon:{DungeonId}`, que le service construit lui-même : le client ne choisit
jamais de groupe, et un token valide ne suffit pas. Un run sans roster (bac à
sable REST) n'est joignable que si `DungeonHub:AllowRunsWithoutRoster` vaut `true`,
ce qui n'est le cas qu'en `Development`.

## 1. Connexion

| | Valeur |
| --- | --- |
| Route | `/hubs/dungeons` (via Traefik en WSS ; en local `http://localhost:8080/hubs/dungeons`) |
| Transport | WebSocket (fallback SSE / long polling géré par le client SignalR) |
| Protocole | JSON, propriétés en camelCase, `Guid` en texte |
| Identité | `X-User-Id` injecté par Traefik (ADR-GLOB-004), résolu via `PlayerIdentityService/ResolvePlayerId` en identifiant Player interne avant de vérifier le roster |
| Traçabilité | `X-Correlation-Id` transmis par la Gateway sur la requête de connexion (sinon généré une fois par connexion) : chaque log de la connexion porte ce `CorrelationId`, et chaque commande y ajoute `CausationId` (= `commandId`), `CommandId`, `DungeonId`, `GameSessionId` et `UserId` |

```ts
import * as signalR from "@microsoft/signalr";

const connection = new signalR.HubConnectionBuilder()
  .withUrl("/hubs/dungeons", { accessTokenFactory: () => keycloak.token })
  .withAutomaticReconnect()
  .build();

connection.on("DungeonStateChanged", (snapshot) => render(snapshot));
await connection.start();
```

Le client SignalR navigateur ne peut pas poser d'en-tête sur un WebSocket : il
envoie le jeton dans la query `access_token`. La règle Traefik du Hub doit donc
valider le jeton depuis cette query, puis injecter `X-User-Id` comme pour le REST.

En développement, le CORS autorise les origines de `Cors:AllowedOrigins`
(`http://localhost:3000`) avec credentials.

### Déconnexion et reconnexion

Le run ne s'arrête jamais pour un membre : le groupe continue sans l'attendre, et le
membre peut revenir à tout moment.

- **Présence** : chaque snapshot porte `party` (`[{ playerId, heroId, presence }]`), avec pour chaque membre du roster
  `connected` (une connexion ouverte sur le run), `disconnected` (plus de
  connexion depuis moins de `DungeonHub:ReconnectionGraceSeconds`, 60 s par
  défaut), `absent` (au-delà) ou `notJoined` (jamais venu).
- **Diffusions** : le groupe reçoit un `DungeonStateChanged` quand un membre
  arrive ou revient (`JoinDungeon`), quand il perd sa dernière connexion, puis
  quand le délai expire (`absent`).
- **Retour** : `JoinDungeon` renvoie le snapshot complet (même état que le
  groupe). Au-delà du délai, la réponse porte aussi un `notice` qui explique que
  le groupe a continué sans lui.
- Un joueur hors du roster ne prend jamais la place d'un absent (`forbidden`).
- La présence est stockée en base (`DungeonRunConnections`,
  `DungeonRunPresence`) : elle est la même sur toutes les instances. Seul l'envoi
  au moment exact de l'expiration est en mémoire ; si l'instance s'arrête, la
  lecture suivante montre quand même `absent`.
- Limite connue : une instance qui s'arrête brutalement laisse ses connexions en
  base, et le membre reste vu `connected` jusqu'à son prochain `JoinDungeon`.

## 2. Méthodes (client → serveur)

Toutes répondent un `DungeonCommandResult` (§4). Une méthode ne lève jamais
d'erreur métier : un refus est une réponse `accepted: false`.

| Méthode | Paramètre | Effet |
| --- | --- | --- |
| `JoinDungeon` | `{ dungeonId }` | Résout l'identité authentifiée et vérifie que le joueur est dans le roster, puis rejoint le groupe `dungeon:{dungeonId}` et renvoie le snapshot courant. Refusé (`forbidden`, sans snapshot) si l'identité est inconnue ou hors du roster. Rappeler pour se resynchroniser (après reconnexion, conflit, etc.). Obligatoire avant toute commande : une connexion n'envoie des commandes qu'aux runs qu'elle a rejoints. |
| `MoveHero` | `{ commandId, dungeonId, direction }` | Déplace **le héros du joueur connecté**, d'une tuile (`north`, `east`, `south`, `west`), puis les mobs jouent. Chaque joueur déplace le sien, où il veut : voir « Déplacement par héros ». Entrer dans la grille ouverte de la salle du boss place le héros dans la porte (voir « La porte »). |
| `DrinkPotion` | `{ commandId, dungeonId, itemInstanceId }` | Le héros du joueur appelant boit une potion de son sac, hors combat. Dungeon la fait consommer par Reward, puis applique ses seuls effets `RESTORE_HP` et `RESTORE_MANA`, plafonnés au maximum donné par Player. Ne coûte pas de tour : les mobs ne jouent pas. Refusé sans rien consommer pendant une rencontre (`inCombat`), sur un run terminé, si la vie et le mana sont pleins, si la potion n'aurait aucun effet utile, ou sur un run sans roster (`refused`). |
| `RetryEncounter` | `{ commandId, dungeonId }` | Redemande à Combat le combat d'une rencontre `pending` ou `failed`, avec la **même** clé d'idempotence (jamais un second combat). `JoinDungeon` relance aussi une rencontre en attente. |
| `OpenChest` | `{ commandId, dungeonId, elementId }` | Ouvre le coffre (élément `item` de l'étage courant) sur la case du groupe ou une case voisine. **Une seule ouverture par coffre et par run** : voir « Coffres ». Le butin revient dans `loot` de la réponse à l'ouvreur ; tout le groupe reçoit le snapshot (`openedChestElementIds`). |
| `SpawnMob` | `{ commandId, dungeonId, kind, x, y }` | **Debug.** Pose un mob (`zombie`, `mage`, `goblin`, `bat`) sur une case de sol libre d'une salle. Refusé (`refused`) hors de l'environnement `Development`, puis hors du bac à sable : en `Development` seulement, la seed réservée `0000000SANDBX` génère, sur chaque étage, deux salles nues (le départ au sud, une salle vide au nord) puis les cinq salles easter egg, en colonne et reliées par des couloirs droits, sans ennemi ni boss ; ailleurs, c'est une seed ordinaire. Les mobs ne jouent pas au spawn mais au prochain déplacement du héros. |

`dungeonId` = `runId` renvoyé par `CreateDungeonRun` (gRPC) ou par
`POST /api/v1/dungeon-runs`.

```ts
const join = await connection.invoke("JoinDungeon", { dungeonId });
if (!join.accepted) throw new Error(join.error.message);
render(join.snapshot);

const move = await connection.invoke("MoveHero", {
  commandId: crypto.randomUUID(),
  dungeonId,
  direction: "east",
});
```

### `CommandId` et retries

Chaque commande porte un `commandId` (UUID) choisi par le client. Si la connexion
coupe avant la confirmation, renvoyer la même commande avec le même identifiant.
Pour `MoveHero`, `SpawnMob` et `DrinkPotion`, PostgreSQL valide ensemble la modification du run
et l'enregistrement de la commande. Après une reconnexion sur n'importe quel pod,
un rejeu accepté renvoie l'état courant sans appliquer l'action une deuxième fois.

Donner un nouvel identifiant à chaque nouvelle action. La réutilisation d'un
identifiant avec d'autres paramètres sur le même run renvoie `conflict`. Une
commande refusée par le jeu peut être réévaluée. `RetryEncounter` s'appuie sur
l'identifiant de la rencontre pour éviter d'ouvrir deux combats.

### Coffres

- **Une fois par run** : un coffre déjà ouvert est refusé (`refused`, « already
  opened ») sans redemander de butin à Rewards. Deux membres qui ouvrent le même
  coffre en même temps sont sérialisés sur le run : l'un l'ouvre, l'autre reçoit
  ce refus.
- **Clé de cause stable** : Rewards reçoit comme `command_id` un UUID v8 (SHA-256) de
  `run/étage/coffre`. Toute tentative pour ce coffre de ce run envoie la même clé,
  et deux runs d'une même seed n'en partagent jamais.
- **Rewards indisponible** : `unavailable`, le coffre reste fermé et rien n'a
  changé. Rejouer avec le **même** `commandId` : la même clé est renvoyée, Rewards
  ne donne jamais deux fois le butin.
- **Rejeu** d'un `OpenChest` accepté : renvoie le même butin (Rewards idempotent)
  sans rouvrir ni consommer de tour.
- **Pendant un combat** : `inCombat`.
- **Destinataire du butin** : seul le héros du joueur qui ouvre le coffre peut le réclamer.
- L'API HTTP `POST /api/v1/dungeon-runs/{runId}/chests/{elementId}/open` suit
  les mêmes règles (409 déjà ouvert, 503 Rewards indisponible), sans `commandId`.

`DrinkPotion` consomme la potion chez Reward avant d'enregistrer le run. Après une
réponse `unavailable` ou `internal`, ou sans réponse, la potion a pu être prise :
renvoyer la même commande avec le **même** `commandId`. Reward rend alors les mêmes
effets sans prendre de seconde potion. Avec un nouvel identifiant, la première
potion serait perdue.

## 3. Événement (serveur → client)

| Événement | Payload | Quand |
| --- | --- | --- |
| `DungeonStateChanged` | snapshot (§5) | Après chaque changement accepté : `MoveHero`, `SpawnMob`, `DrinkPotion`, ouverture d'un coffre et `boss-defeats` reçu de Combat. Envoyé à tout le groupe, y compris l'émetteur. |

Le snapshot est complet et autoritatif : le client **remplace** son état, il ne
le patche pas. Recevoir le même snapshot deux fois (ack + événement) est sans
effet.

## 4. `DungeonCommandResult`

```json
{
  "commandId": "0192f1c4-...",
  "accepted": true,
  "error": null,
  "snapshot": { "...": "voir §5" },
  "loot": null,
  "notice": null
}
```

`notice` : un message à montrer au joueur, par exemple au retour d'une absence
plus longue que le délai de reconnexion ; `null` sinon.

`loot` : le butin renvoyé par Rewards, seulement dans la réponse acceptée d'un
`OpenChest` (`{ rewardId, chestId, floor, difficulty, alreadyGenerated, items:
[{ itemId, name, rarity, quantity }] }`), `null` sinon.

Codes de refus : `validation`, `notFound`, `forbidden`, `refused`, `conflict`,
`unavailable`, `internal`, et `inCombat` (un combat est en cours : ni déplacement ni
potion avant son issue).

Refus :

```json
{
  "commandId": "0192f1c4-...",
  "accepted": false,
  "error": { "code": "refused", "message": "The hero cannot move to (12, 7): a Wall tile is not walkable." },
  "snapshot": null
}
```

| `error.code` | Équivalent HTTP | Cause | Action client |
| --- | --- | --- | --- |
| `validation` | 422 | `commandId` vide, direction inconnue, id manquant | Corriger la requête |
| `notFound` | 404 | Run inconnu | Revenir au lobby |
| `forbidden` | 403 | Joueur hors du roster du run, ou commande sur un run que la connexion n'a pas rejoint. Aucun état du run n'est renvoyé | Revenir au lobby, ou `JoinDungeon` d'abord |
| `refused` | 409 | Règle de jeu : mur, eau, lave, grille fermée, pas vers un mob, run terminé, run d'une ancienne version du générateur, potion sans effet ou absente du sac | Afficher, rien n'a changé |
| `conflict` | 409 | Deux commandes simultanées sur le même run | `JoinDungeon` puis rejouer avec un **nouveau** `commandId` |
| `inCombat` | 409 | Une rencontre est ouverte : ni déplacement ni coffre | Attendre l'issue du combat |
| `unavailable` | 503 | Player ou Reward ne répond pas | Réessayer avec le **même** `commandId` |
| `internal` | 500 | Erreur serveur | Réessayer plus tard |

`commandId` vaut `null` pour `JoinDungeon`.

## 5. Snapshot

Même forme que `GET /api/v1/dungeon-runs/{runId}` :

```json
{
  "id": "0192f1c4-...",
  "gameSessionId": "0192f1c3-...",
  "seed": "0KX4M2T9QZ7PA",
  "generatorVersion": 7,
  "status": "active",
  "floorCount": 4,
  "currentFloor": 0,
  "hero": { "x": 12, "y": 8 },
  "gateDeadline": null,
  "turn": 1,
  "floorBossDefeated": false,
  "currentRoomId": 3,
  "elementsHere": [],
  "mobs": [{ "...": "voir DEPLACEMENT_MOBS.fr.md §7" }],
  "killedMobs": [],
  "openedChestElementIds": [],
  "discoveredRoomIds": [3],
  "visitedTiles": "AAAAAAAg...",
  "startedAt": "2026-10-20T10:00:00+00:00"
}
```

Le champ `status` vaut `active`, `won`, `lost` ou `abandoned`. Une fois le donjon terminé,
une réponse tardive de Combat ne modifie plus son état. Charger la carte une fois par étage avec `GET /api/v1/dungeons/{seed}/map?floor={currentFloor}`
(cacheable, revalidée par `ETag`). Un `enemy` ou `boss` dans `elementsHere` marque l'endroit
où Combat prend la main.

### Exploration (fog of war)

L'exploration de l'étage courant est stockée par Dungeon, pas par le client :
recharger la page ou changer de navigateur la conserve. Elle repart de zéro à
chaque nouvel étage.

| Champ | Contenu |
| --- | --- |
| `discoveredRoomIds` | Salles découvertes : le héros s'y est tenu ou s'est tenu sur une de leurs portes. Leurs mobs savent que le groupe est là. |
| `visitedTiles` | Tuiles où un héros s'est tenu, en bitset base64, ligne par ligne : la tuile `i = y * width + x` est le bit `i % 8` (poids faible d'abord) de l'octet `i / 8`. `width` est celle de la carte de l'étage. Chaîne vide pour un run créé avant cet ajout, jusqu'à son prochain déplacement. |

Le client reconstruit son brouillard en rejouant sa règle de révélation sur
chaque tuile visitée.

### Déplacement par héros (ADR-GLOB-013)

Chaque héros a sa propre place : `heroes[].x` et `heroes[].y`, sur l'étage courant (qui est le même
pour tous). Le champ `hero` reste, pour un client qui ne connaît qu'un héros : la place du premier
héros encore debout.

- **Qui bouge qui.** `MoveHero` déplace uniquement le héros du joueur que le hub a identifié au
  `JoinDungeon`. Un héros ne peut pas bouger celui d'un autre.
- **Temps réel léger.** Pas de tour global : chaque pas accepté d'un héros fait jouer les mobs une
  fois. Les commandes d'un run sont sérialisées (jeton `turn`) ; une commande simultanée peut
  répondre `conflict` : se resynchroniser par `JoinDungeon` puis renvoyer une **nouvelle** commande.
  Aucune cadence minimale entre deux pas n'est imposée pour l'instant.
- **Cases partagées.** Deux héros peuvent se tenir sur la même tuile : personne ne bloque un couloir.
- **Mobs.** Un mob poursuit le héros vivant le plus proche (distance à pied). Un contact avec
  n'importe quel héros vivant ouvre **un seul** combat avec **tous** les héros vivants du run, où
  qu'ils soient ; le héros qui a provoqué le contact reste sur sa case. Pendant un combat aucun héros
  vivant ne bouge (`inCombat`).
- **Brouillard partagé.** `visitedTiles` et `discoveredRoomIds` sont ceux du groupe, alimentés par
  tous les héros.
- **Fantômes.** Un héros à 0 point de vie (`ghost: true`) ne ressuscite pas. Il marche encore, même
  pendant un combat, mais traverse les mobs sans les réveiller, n'ouvre aucun coffre
  (`refused`), n'entre pas dans la porte, n'est pas poursuivi et ne combat plus.

### La porte

Marcher dans la porte ouverte d'un étage (boss vaincu) y **retient** le héros (`atGate: true`, il ne
bouge plus). Le premier héros qui y entre lance un compte à rebours de **10 secondes**
(`gateDeadline`, UTC) ; les autres vivants ont ce temps pour la rejoindre.

- Si tous les héros vivants sont dans la porte avant l'échéance, l'étage change aussitôt.
- Sinon, à l'échéance, **tous** les héros descendent à l'entrée de l'étage suivant : ceux qui n'ont
  pas rejoint la porte, les fantômes et les absents compris. Le client fait un fondu puis remplace
  son état.
- Un run qui n'a qu'un héros vivant descend tout de suite, comme avant.
- L'échéance est stockée avec le run et jouée par un minuteur serveur
  (`GateTimerWorker`, sur chaque instance, une fois par seconde) : un joueur qui n'arrive jamais ne
  bloque personne. Une commande reçue après l'échéance fait descendre le groupe au lieu de jouer son
  pas, qui visait l'étage du dessus.

### Rencontre (combat)

Champs additifs du snapshot :

```json
"encounter": {
  "id": "0192…", "status": "active", "trigger": "collision",
  "combatId": "…", "mobIds": ["…", "…"], "bossId": null, "outcome": null
},
"heroes": [{
  "heroId": "…", "currentHp": 68, "currentMana": 21,
  "playerId": "…", "x": 12, "y": 8, "ghost": false, "atGate": false
}],
"combatEnabled": true
```

`encounter` : `null`, ou le combat en cours (`pending`, `active`, `failed`), ou
celui réglé sur ce tour (`resolved`, montré une fois). `mobs[].inCombat` marque
les mobs engagés. `combatEnabled` : un contact ouvre un vrai combat (mode
`Combat` et run avec participants). Voir `DEPLACEMENT_MOBS.fr.md` §6.

Un contact (pas vers un mob, mob qui rejoint le héros, pas vers le boss) ouvre
**un seul combat pour tout le groupe** : `CreateCombat` reçoit tous les héros du
roster, et l'`id` de la rencontre est sa clé d'idempotence. Un `RetryEncounter`,
un nouveau `JoinDungeon` ou un rejeu ne crée donc jamais de second combat. Tant que
la rencontre est ouverte (`pending`, `active` ou `failed`), `MoveHero` et
l'ouverture de coffre sont refusés avec `inCombat`. Un échec de Combat laisse la
rencontre en `failed`, jamais réglée par défaut. Quand Combat rapporte l'issue
(`ReportCombatResult`), le groupe reçoit le snapshot et reprend l'exploration, ou
le run se termine sur une défaite. Dungeon ne gère ni l'ordre des tours ni les
dégâts : c'est le rôle de Combat.

## 6. Pour les autres services

| Squad | Appel | Transport |
| --- | --- | --- |
| Front | `JoinDungeon`, `MoveHero`, `DrinkPotion`, écoute `DungeonStateChanged` | SignalR `/hubs/dungeons` |
| Front | Carte d'un étage | REST `GET /api/v1/dungeons/{seed}/map` |
| Front | Classe et apparence des héros, au chargement du run | REST `GET /api/v1/dungeon-runs/{runId}/heroes` |
| Front | Ouvrir un coffre → `{ run, loot }` | REST `POST /api/v1/dungeon-runs/{runId}/chests/{elementId}/open` |
| Player | Démarrer le run d'une `GameSession` → `runId` à transmettre au client | gRPC `DungeonRunService/CreateDungeonRun` ([Dungeon.Contracts](../../Dungeon.Contracts/README.md)) |
| Dungeon → Player | Lire la classe, l'apparence et les maximums de vie et de mana d'un héros du run, comme Combat | gRPC `PlayerHeroService/GetCombatantSnapshot` (`Player.Contracts` ≥ 6.0.0) |
| Dungeon → Reward | Consommer la potion bue par un héros | gRPC `RewardInventoryService/UseRunConsumable`, clé = `{runId}:{commandId}` |
| Combat | Issue d'un combat ouvert par Dungeon (`won` / `lost` / `fled`, PV/mana, mobs vaincus) | gRPC `DungeonCombatService/ReportCombatResult`, idempotent. Diffuse `DungeonStateChanged` aux joueurs. En mode `Stub`, le boss reste vaincu par le REST provisoire `POST /api/v1/dungeon-runs/{runId}/boss-defeats` (refusé en mode `Combat`). |
| Dungeon → Combat | Ouvrir le combat d'une rencontre (pack 1..N ou boss) | gRPC `CombatService/CreateCombat`, clé = id de la rencontre, appelé après le commit. Chaque héros part avec le `player_id` de son propriétaire : Combat n'autorise que ce joueur à agir avec lui. Un run sans joueur (avant le roster, ou bac à sable REST) envoie un identifiant vide que Combat refuse : la rencontre reste `failed`. |

Séquence solo :

```mermaid
sequenceDiagram
  participant F as Client de jeu
  participant P as Player
  participant D as DungeonHub / Dungeon
  F->>P: StartSession(CommandId)
  P->>D: gRPC CreateDungeonRun
  D-->>P: runId + seed
  P-->>F: SessionStateChanged(runId)
  F->>D: JoinDungeon(dungeonId = runId)
  D-->>F: ack + snapshot
  F->>D: MoveHero(commandId, dungeonId, "east")
  D-->>F: ack + snapshot
  D-->>F: DungeonStateChanged(snapshot)
```

## 7. Pas encore en place

- Partage du butin entre les membres : Rewards réserve un coffre au héros qui l'ouvre
  (`openerHeroId`) ; la répartition au reste du groupe n'est pas modélisée.
