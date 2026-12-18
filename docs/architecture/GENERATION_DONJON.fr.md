# Génération procédurale du donjon

> US-DUNGEON-01 (un nouveau donjon à chaque exploration) et US-DUNGEON-02
> (un donjon reproductible à partir d'une seed).

## 1. Qui fait quoi

| Responsabilité | Où | Pourquoi |
| --- | --- | --- |
| Générer le donjon (salles, portes, obstacles, éléments) | Service Dungeon, couche Domain | ADR-GLOB-011 : Dungeon possède le `DungeonRun`. Combat et Inventory doivent lire les mêmes positions par seed (US-DUNGEON-02). |
| Placer les silhouettes d'ennemis et choisir leur type de déplacement | Service Dungeon, couche Domain | Même raison : la carte, et ce qui s'y déplace, appartient au Dungeon. |
| Ce que rapporte un combat (loot) | Service Rewards | Dungeon ne pose aucun objet dans les salles de combat ; seuls les coffres des salles au trésor sont sur la carte. |
| Contenu du pack d'une silhouette (monstres, statistiques, capacités) | Service Combat | Combat génère les monstres à la demande ; il peut s'appuyer sur `(seed, étage, id de l'élément)` pour rester déterministe. |
| Valider un déplacement | Service Dungeon, `DungeonRun.MoveHero` | ADR-FE-008 : le backend est la seule source de vérité. |
| Choisir les tuiles du tileset, animer, brouillard de guerre | Front Nuxt, feature `dungeon` | Le choix d'un sprite est une décision de présentation, pas une règle métier. |

Le client ne génère jamais le donjon : il le reçoit, le dessine, et **prédit**
les déplacements avec la même règle de franchissabilité que le backend, qui
tranche.

## 2. L'algorithme

La génération est une fonction pure de `(seed, réglages, version)` : pas
d'horloge, pas de `System.Random`, pas de collection ordonnée par hachage, pas
de flottant.

Un donjon compte **4 étages de 10 salles** (40 salles). Chaque étage se
termine par un boss ; celui du dernier étage est le boss final.

1. **Graphe de salles** (`RoomGraphBuilder`). Les salles d'un étage sont posées
   sur une grille de 13 × 13 cases. On part du centre, et chaque nouvelle salle
   est **accrochée à une salle existante** : l'étage est connexe par
   construction et contient exactement le nombre de salles demandé, sans boucle
   de ré-essai qui pourrait échouer. Les cases touchant une seule salle sont
   préférées (60 %), ce qui produit des branches et des culs-de-sac.
2. **Boucles.** Deux salles voisines non reliées reçoivent une porte
   supplémentaire avec 30 % de chance : moins d'allers-retours.
3. **Salle du boss et descente.** La salle du boss est choisie *après* les
   boucles : le boss attend au bout de la plus longue branche. Sur les étages
   qui ne sont pas les derniers, la sortie est une **grille** (`gate`) au milieu
   du mur nord de la salle du boss, fermée tant que le boss de l'étage n'est
   pas vaincu : aucune salle ne peut donc se trouver au nord. Si la salle du
   boss n'a de place qu'au sud, l'étage entier est retourné de haut en bas. On
   arrive sur un étage par une échelle, au centre de la salle de départ.
4. **Types de salles par quotas** : par étage, 1 départ, 1 boss, 1 trésor (en
   priorité dans un cul-de-sac), 1 salle vide et 6 salles de combat.
5. **Salles dessinées à la main** (`RoomTemplates`). Chaque salle reçoit un
   gabarit, tiré au sort parmi ceux de son type selon sa rareté (commun 8,
   peu commun 3, rare 1), en miroir ou non ; un gabarit ne revient pas sur un
   étage tant qu'un autre du même type reste disponible. Les gabarits sont dans
   `Services/Generation/Templates/` :

   | Type | Gabarits |
   | --- | --- |
   | Départ | 5 (`StartRoomTemplates`) |
   | Combat | 28 (`CombatRoomTemplates`), dont 10 servent aussi de salle vide |
   | Trésor | 8 (`TreasureRoomTemplates`) |
   | Vide | 7 (`EmptyRoomTemplates`), plus les 10 gabarits de combat partagés |
   | Boss | 8 (`BossRoomTemplates`), avec une tuile praticable sous la grille |

   Légende d'un gabarit : `.` sol, `#` mur, espace = fosse, `o` tonneau ou
   jarre, `I` colonne, `=` balustrade, `g` grille d'égout (praticable), `~`
   eau, `^` lave, `T` tombe, `t` piège, `$` trésor, `B` boss. Les gabarits ne
   placent pas les ennemis : c'est le générateur qui le fait. Tout gabarit a
   des dimensions impaires, un centre praticable et une tuile praticable au
   milieu de chaque côté ; un test vérifie chacun.
6. **Tuiles** (`FloorBuilder`). Chaque colonne de la grille est aussi large que
   sa plus grande salle (plus une marge de 3 tuiles de chaque côté), chaque
   ligne aussi haute que sa plus grande salle. Chaque salle est centrée dans sa
   case : les salles d'une même ligne partagent la même ligne centrale, celles
   d'une même colonne la même colonne centrale. Le couloir entre deux voisines
   est donc une ligne droite qui arrive au milieu d'un côté. Les murs sont
   posés ensuite autour de tout ce qui n'est pas du vide : fosses, cloisons et
   balustrades comprises.
7. **Contenu.** Posé sur les emplacements des gabarits : le boss sur `B`, seul
   dans sa salle, les trésors sur `$` et tous les pièges `t` (élément `trap`,
   franchissable : c'est au service Combat d'en appliquer les dégâts). Les
   salles de combat ne contiennent aucun objet : ce que rapporte un combat,
   c'est Rewards qui le décide.

   Les **ennemis** sont placés par le générateur, sans emplacement dans les
   gabarits, et seulement dans les salles de combat : de 1 à 4 par salle,
   `1 + profondeur × 2 / profondeurMax`, plus un avec 35 % de chance (la
   profondeur est le nombre de portes depuis la salle de départ). Une case
   accueille un ennemi si :

   - c'est du sol simple, sans piège ;
   - elle est à **plus de 2 cases de toute porte** de la salle (diagonales
     comprises) : entrer dans une salle ne déclenche jamais un combat ;
   - **aucun mur** ne l'entoure, sur ses 8 voisines : le mob a de la place
     pour bouger. Dans les deux labyrinthes, où chaque case touche un mur,
     cette règle est levée ;
   - elle est à **au moins 3 cases** des autres ennemis de la salle : chaque
     pack reste une silhouette distincte.

   Toute salle de combat reçoit au moins un ennemi.

   Chaque ennemi est une **silhouette** : sur la carte, elle représente un pack
   dont Combat décide le contenu (monstres, statistiques, capacités). Dungeon
   ne décide que son **type de déplacement** (`kind`), tiré uniformément. Place,
   nombre et type des ennemis sont tirés dans le même flux (`Mobs`) :

   | `kind` | Déplacement prévu (US déplacement, à venir) |
   | --- | --- |
   | `zombie` | lent, va droit sur le héros |
   | `mage` | se téléporte de 3 en 3 ; des particules annoncent sa prochaine case |
   | `goblin` | se dirige vers une porte, une sortie ou un couloir pour le bloquer |
   | `bat` | se déplace en diagonale |

   Le boss n'a pas de type : il reste immobile et doit être vaincu pour ouvrir
   la grille.
8. **Validation** (`DungeonValidator`). Chaque donjon généré est revérifié :
   10 salles par étage, un boss par étage dans sa salle, une seule grille par
   étage (sauf le dernier, qui n'en a pas) **dans le mur nord de la salle du
   boss**, arrivée au centre de la salle de départ, toute tuile praticable
   atteignable depuis l'entrée, éléments sur des tuiles libres de leur salle,
   un `kind` sur chaque ennemi et sur aucun autre élément. Une violation lève
   une exception plutôt que de livrer un donjon cassé.

## 3. Seed et déterminisme

- **Format.** 64 bits, partagés en 13 caractères base32 de Crockford
  (`0KX4M2T9QZ7PA`). Pas de I, L, O ni U ambigus. Les tirets et les minuscules
  sont acceptés à la saisie.
- **Nouvelle seed.** Tirée par `RandomNumberGenerator` (imprévisible), puis
  vérifiée contre la base : deux explorations n'ont jamais la même seed.
- **PRNG.** xoshiro256\*\*, initialisé par SplitMix64, avec un tirage borné sans
  biais (méthode de Lemire). Ses sorties sont figées par des tests contre les
  algorithmes de référence.
- **Pièges évités.** `System.Random(seed)` : son algorithme peut changer entre
  versions de .NET. `string.GetHashCode()` / `HashCode` : aléatoires à chaque
  démarrage du processus. `double` : arrondis variables selon la plateforme.
  Itération d'un `HashSet`/`Dictionary` : ordre non garanti.
- **Flux indépendants.** Chaque étape et chaque étage tire dans son propre flux
  dérivé de la seed (`RandomStream`) : plan (`Layout`), gabarits
  (`RoomTemplates`) et ennemis (`Mobs`). Les flux 2 (anciennes formes de
  salles) et 3 (ancien `Content` : ennemis et loot sur les emplacements des
  gabarits) ne sont plus tirés et ne doivent pas être réutilisés. Ajouter un
  tonneau ne décale pas le plan, déplacer un ennemi ne change pas les salles,
  et un étage inférieur peut être généré sans ceux du dessus.
- **Version.** `DungeonGenerator.CurrentVersion` est stockée avec chaque run.
  Un test *golden master* échoue dès qu'une modification change le donjon
  d'une seed existante : il faut alors incrémenter la version (et garder
  l'ancien algorithme si les anciennes runs doivent rester rejouables).
  Historique : **2** salles plus grandes et variées, colonnes, balustrades,
  pièges ; **3** salles dessinées à la main, un boss par étage qui garde la
  salle d'escalier ; **4** plus de salle d'escalier, échelle au centre de la
  salle de départ et sortie par la grille de la salle du boss, eau, lave et
  tombes ; **5** un type de déplacement sur chaque silhouette d'ennemi ;
  **6** ennemis placés par le générateur loin des portes et des murs, boss
  seul dans sa salle, plus de loot dans les salles de combat ; **7** identifiants
  d'éléments en UUID déterministes au lieu d'index.
  Version actuelle : **7**. Une run créée dans une version antérieure répond
  409 : il faut lancer une nouvelle exploration.
- **Seed inconnue.** `GET /dungeons/{seed}/...` répond 404 pour une seed
  qu'aucune run n'a utilisée, et 422 pour une seed mal formée. Le donjon
  n'est jamais stocké : il est régénéré à la demande (environ 13 ms pour les
  4 étages, mesuré en version 3) et gardé en cache mémoire.
- **Rejouer.** `POST /dungeon-runs` avec une `seed` crée une nouvelle run sur
  le même donjon, avec les réglages et la version de la run d'origine.

## 4. API

| Méthode et route | Rôle | Codes |
| --- | --- | --- |
| `POST /api/v1/dungeon-runs` `{ gameSessionId, runId?, seed?, heroIds? }` | Crée une run et génère son donjon. Idempotent par `runId`. `heroIds` : les héros du groupe, comme les envoie Player en gRPC. | 201, 409, 422 |
| `GET /api/v1/dungeon-runs/{runId}/heroes` | Héros de la run et apparence choisie dans l'éditeur de Player (`gender`, `skinTone`, `hairStyle`, `hairColor` absent pour un chauve), avec sa classe (`classCode`) dont le client déduit le couvre-chef et l'équipement comme en combat, lues chez Player à chaque appel : un changement se voit au prochain chargement. Si Player ne connaît pas le héros ou l'a supprimé, est injoignable ou répond une valeur inutilisable, l'apparence par défaut est renvoyée avec `isDefaultAppearance: true`, sans échec. | 200, 404 |
| `GET /api/v1/dungeon-runs/{runId}` | État de la run : héros, tour, salle courante, éléments sous le héros, mobs vivants de l'étage (`mobs`, voir `DEPLACEMENT_MOBS.fr.md` §7). 409 si la run date d'une version antérieure du générateur. | 200, 404, 409 |
| `POST /api/v1/dungeon-runs` `{ gameSessionId, runId?, seed? }` | Crée une run et génère son donjon (lanceur de développement ; Player passe par le gRPC `CreateDungeonRun`). Idempotent par `runId` et par `gameSessionId` : 409 si le `runId` appartient à une autre session. | 201, 409, 422 |
| `GET /api/v1/dungeon-runs/{runId}` | État de la run : héros, tour, salle courante, éléments sous le héros, mobs vivants de l'étage (`mobs`, voir `DEPLACEMENT_MOBS.fr.md` §7), coffres ouverts de l'étage (`openedChestElementIds`). 409 si la run date d'une version antérieure du générateur. | 200, 404, 409 |
| `POST /api/v1/dungeon-runs/{runId}/boss-defeats` | Enregistre la victoire sur le boss de l'étage : la grille s'ouvre ; sur le dernier étage, la run est gagnée (`won`). À appeler par Combat ; le héros doit être dans la salle du boss. | 200, 404, 409 |
| `POST /api/v1/dungeon-runs/{runId}/chests/{elementId}/open` | Ouvre un élément `item` dans la zone de 3×3 cases autour du héros. Dungeon vérifie la proximité, demande à Rewards de générer/rejouer le loot, puis persiste l'ouverture uniquement après confirmation. La réponse vaut `{ run, loot }` : `run` est le snapshot autoritaire et `loot` reprend le résultat Reward (`rewardId`, contexte, `alreadyGenerated`, `items`). | 200, 404, 409, 422, 500 |
| `GET /api/v1/dungeons/{seed}/map?floor=0` | Étage complet : `rows` (1 caractère par tuile, décodé par `legend`), salles, éléments. | 200, 404, 422 |
| `GET /api/v1/dungeons/{seed}/cell?x=&y=&floor=0` | Type d'une tuile, sa salle et ses éléments (Combat, Inventory). | 200, 404, 422 |

Le déplacement, descente par la grille ouverte comprise, passe par le Hub
SignalR `/hubs/dungeons` (`MoveHero`) : voir [DUNGEON_HUB.fr.md](DUNGEON_HUB.fr.md).

Pour l'ouverture d'un coffre, l'index d'étage Dungeon (0 à 3) est transmis à
Rewards sous forme `floor + 1`. L'intégration actuelle utilise la difficulté
`NORMAL` tant que Dungeon n'expose pas de difficulté de run. Les seeds de
développement de Rewards couvrent les étages 1 à 4 en `NORMAL` et `HARD` ;
les tables manquantes sont ajoutées au redémarrage de Rewards sans réinitialiser
les données existantes.

Le `command_id` et le `chest_id` envoyés à Rewards sont directement l'UUID stable
de l'élément de coffre généré par Dungeon. Dungeon n'applique aucun hash : un retry
réutilise donc le même identifiant idempotent et rejoue le même loot. Le contrat
Reward vient du package NuGet `Reward.Contracts`.

Types de tuiles (`legend`) : `void`, `floor`, `wall`, `door`, `obstacle`,
`pillar`, `fence`, `gate`, `grate`, `water`, `lava`, `tomb`, `decoration`. Sont praticables
`floor`, `door` et `grate`. On ne se tient jamais sur `gate` : y entrer une fois
le boss de l'étage vaincu (champ `floorBossDefeated` de la run) fait descendre.

Un élément vaut `{ id, type, x, y, roomId, kind }`, `id` étant un UUID stable
pour la seed et l'étage. Types d'éléments : `enemy`, `boss` (un par étage),
`item`, `trap`, `decoration` (§5 bis). `kind` vaut `zombie`, `mage`, `goblin`
ou `bat` sur un `enemy`, ce que montre une `decoration`, et `null` sur les autres.

Un étage de 10 salles (5 500 à 13 000 tuiles) pèse environ 13 Ko en JSON (10 à
18 Ko), moins de 2 Ko compressé, contre plusieurs centaines de Ko avec un objet
JSON par tuile. Les réponses `map` et `cell` portent
`Cache-Control: public, no-cache` et un `ETag` (empreinte du contenu) : le
navigateur garde l'étage mais le redemande avant chaque usage, et reçoit un 304
sans corps s'il n'a pas changé. Une seed ne donne le même étage que tant que le
générateur, ses gabarits et ses réglages (`EasterEggOneIn`) ne changent pas :
un cache « immuable » garderait sinon un ancien étage, et le front prédirait des
pas que le serveur refuse.

Deux déplacements simultanés sur la même run : `Turn` sert de jeton de
concurrence, le second est refusé (`conflict`) au lieu d'écraser le premier.

## 5. Étages, boss et descente

Réglage par défaut, modifiable par configuration (les runs existantes gardent
leurs réglages) :

```json
"Dungeon": { "Generation": { "RoomCount": 40, "FloorCount": 4 } }
```

- Les 40 salles sont réparties entre les étages : 10 par étage.
- Chaque étage a son boss, au bout de sa plus longue branche. Sur les 3 premiers
  étages, il garde la grille du mur nord de sa salle.
- Vaincre le boss (`POST …/boss-defeats`, par Combat) ouvre la grille ; le
  héros y entre et arrive par l'échelle au centre de la salle de départ de
  l'étage suivant, où la grille est de nouveau fermée.
- Vaincre le boss du dernier étage gagne la run (`status: won`).
- Les étages sont indépendants : le front précharge l'étage suivant dès
  l'arrivée, la descente est instantanée.
- Le combat n'existe pas encore : en attendant le service Combat, le front
  appelle cet endpoint quand le héros marche sur le boss.

## 5 bis. Salles easter egg (légendaires)

Cinq salles hommage, purement décoratives (aucun ennemi, aucun loot) : deux pour
Outer Wilds (le vaisseau ; le feu de camp et sa guimauve), Celeste (une fraise
ailée), Minecraft (un bloc d'herbe) et Portal (les portails bleu et orange au
mur du fond).

- **Rareté `Legendary`** : leurs gabarits (`Templates/EasterEggRoomTemplates.cs`)
  ne sont jamais tirés au poids. Un tirage à part (`EasterEggs`, flux aléatoire
  `EasterEggs`) transforme, une fois de temps en temps, la salle vide d'un étage
  en salle `secret`, puis tire laquelle des cinq : chacune est donc encore plus
  rare.
- **Taux réglable** : un étage sur `EasterEggOneIn` (100 par défaut, soit environ
  une partie sur trente), `0` les désactive :

  ```json
  "Dungeon": { "Generation": { "EasterEggOneIn": 100 } }
  ```

  Le tirage a son propre flux : un étage sans easter egg est construit
  exactement comme avant. Changer le taux change en revanche quelles graines en
  cachent un, parties en cours comprises.
- **Contrat** : salle `type: "secret"` avec `easterEgg` (`outerWildsShip`,
  `outerWildsCampfire`, `celeste`, `minecraft`, `portal`) ; éléments `type: "decoration"` dont `kind` dit ce
  qu'ils montrent (`ship`, `campfire`, `strawberry`, `grassBlock`, `bluePortal`,
  `orangePortal`) ; case `*` (`decoration`) sous un décor, non franchissable. Les
  portails sont posés sur la rangée du haut, franchissable : le front les dessine
  sur le mur au-dessus.
- **Pour tester** : le donjon sandbox de dev (`0000000SANDBX`) empile les cinq
  salles au nord des deux salles nues. Graines où l'easter egg est au premier
  étage, avec le taux par défaut : `0S8QMP5GDPJ11` (vaisseau), `0EANG6PJ9ZAV7`
  (feu de camp), `0XBWXVS90496E` (Celeste), `01GWTHZB70BF7` (Minecraft),
  `0CR57NSZKFK60` (Portal). `EasterEggsTests` les vérifie.
- **En ajouter un** : dessiner ses sprites dans la planche du front, ajouter un
  `DecorationKind` et sa lettre dans `RoomTemplate`, puis un gabarit dans
  `EasterEggRoomTemplates`.

## 6. Vérifications effectuées

Mesures faites en version 3, non refaites depuis :

- 20 000 donjons de 4 étages générés : tous valides, tous différents, 13 ms par
  donjon. Par étage en moyenne : 12 ennemis, 12 pièges.
- 635 cas de tests du domaine (déterminisme, règles de l'US-01, gabarits,
  grille du boss, déplacements, escaliers, PRNG contre les valeurs de
  référence) et 19 tests des handlers concernés.
- Partie complète dans le navigateur : 4 étages, 3 grilles franchies après
  leur boss, victoire sur le boss final ; 729 tours, positions client et
  serveur identiques à chaque pas.

## 7. Suite

- **US déplacement des silhouettes** : spécifiée dans `DEPLACEMENT_MOBS.fr.md`.
- **US déclenchement du combat** : être à une case d'une silhouette, diagonales
  comprises (distance de Chebyshev), lance le combat contre son pack.
- Événement `DungeonRunEnded` à la victoire, défaite ou abandon.
- Pièges : définir avec l'équipe Combat l'effet d'un `trap` (dégâts,
  désamorçage) ; le Dungeon ne fait que les placer.
- Combat : appeler `POST /dungeon-runs/{runId}/boss-defeats` à la victoire sur
  un boss (idéalement par gRPC interne), puis retirer le bouton de test du
  front et restreindre l'endpoint au réseau interne.
