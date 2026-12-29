# Changelog

## [2.21.1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.21.0...v2.21.1) (2026-12-29)


### Fixed

* **deps:** promote stable contracts to main (9c2e4678a0) ([536fb2b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/536fb2b0999a56f16fc03635a8926ce26f558352))
* **deps:** promote stable contracts to main (9c2e4678a0) ([761bace](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/761bace7eff2b23e1a6efcd3eb2495ae39ce3a00))

## [2.21.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.20.0...v2.21.0) (2026-12-25)


### Added

* **contracts:** automate contract updates and verify releases in dungeon ([23aa5e1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/23aa5e16b97eb3dfa9e4aa3cf1b31ebc06c90a95))
* **contracts:** automatiser le cycle des contrats de dungeon ([e856b67](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e856b67bfbf25456914546071f7f53db6a2353a2))

## [2.20.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.19.0...v2.20.0) (2026-12-25)


### Added

* **dungeon:** verify run evidence and publish typed inventory and combat boundaries ([45971d2](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/45971d2c3a26441ed50162b5fc6ba38b373ef1df))


### Fixed

* **ci:** allow GitHub to validate the shared contract maintenance jobs ([2ea96d4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/2ea96d463ffcbd62d08aa16e76ea568e32368f8b))
* **ci:** unblock contract dependency updates on dev ([03f60b5](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/03f60b59d71b320bc3903958a72cb740fc3e236f))
* **dungeon:** preserve closed runs and restrict loot to verified victories ([f8f26d5](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/f8f26d58bff95b4b43fd025a2f6012e09cc447e7))
* **dungeon:** tie inventory and exploration evidence to the run ([ed320cc](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ed320ccbd2576c25e16462a8b1d8565d20248ec8))

## [2.19.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.18.0...v2.19.0) (2026-12-24)


### Added

* **dungeon:** figer le groupe de départ et les preuves de fin de combat et de partie ([a65a529](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a65a5293054a2dfee16185f9d2ea6135d6b45c6d))
* **dungeon:** mesurer l’activité et les arrivées aux portes ([b8e5cce](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b8e5cce13176bec9f2c548f75f0bf01e2404cfb9))
* **dungeon:** record living gate arrivals and server activity intervals ([a9bcc1c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a9bcc1c64953d6ab54421ff59ef8ef3a8fefa2a0))
* **dungeon:** tracer l’exploration et clôturer les preuves du lot C ([28555d1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/28555d162e81977438a39077df8da6ced8246d3c))
* record exploration actions and close run evidence through the outbox ([d0c8c81](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d0c8c817d0ee6ebaf46200b8f27edf53e026c258))
* retain the initial party, combat acceptance and final hero evidence ([4af9d63](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/4af9d63ef231c7144f0f0f272b6270af663986e6))


### Fixed

* clear the open SonarCloud issues ([7bf715c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/7bf715ca55b90edb6ce45cf363047db7334723a3))
* **dungeon:** preserve roster and outcome facts across run departures ([f396a31](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/f396a311f00b4a17010bb967caf5c692d96fc3ad))
* **dungeon:** preserve run membership and terminal timestamps (lot A) ([64782fc](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/64782fcc9307421b503275e678902f7d4602c767))
* **dungeon:** resolve the hero types shared with Leaderboard.Contracts 4 ([10ea207](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/10ea2072b73f72b023dc6f3ec385e258686efa08))
* **dungeon:** resolve the hero types shared with Leaderboard.Contracts 4 ([56855f8](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/56855f84d1bbf9231ffb239e0727ca58481ed2ac))
* **logging:** keep the concurrency exception when a gate closing is skipped ([a304b4a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a304b4a05d3b928f0e38cdd507bdf6c762a08984))
* **logging:** keep the gRPC exception when a hero appearance is unavailable ([adc13a7](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/adc13a747a7e462b52eb5908b1f79b46530d857b))


### Performance

* **mobs:** build the spawn receipt with string.Create ([d951a3b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d951a3bf29b7cf7068ef93309ec35ec036aa0e62))


### Changed

* **api:** bind the user id header when opening a chest ([c55d74d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/c55d74d77ce1500aceaef7d549123ad91f03515b))
* **api:** split the run actions out of DungeonRunController ([14617ad](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/14617ad85a12aa07df3d6dfc33099e5cad0557b6))
* **domain:** make DamageCalculator static ([962f5ce](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/962f5ceb88a94e799a91c4419e019773f1fc6665))
* **mobs:** extract the start of a fight from the mob turn ([463b42d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/463b42d6afd2ce13031d1f9b8145636643ddc579))
* **run:** expose the living hero positions through a method ([b7565bb](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b7565bb991cbeff5c5308a3cf6130dfd703dbc43))
* **run:** sort the mobs in a method instead of a copying property ([aca0ddb](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/aca0ddb6403a9c4ae3ce99d8ba848b32bc442458))

## [2.18.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.17.1...v2.18.0) (2026-12-21)


### Added

* **dungeon:** refill the flasks of a hero entering its run ([cbff6d2](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/cbff6d298e1bc64a3ccb71aeef28c5de71b7a399))
* **dungeon:** refill the flasks of a hero entering its run ([89c922b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/89c922b2d1b16f7528aeeef50054a922c9480229))

## [2.17.1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.17.0...v2.17.1) (2026-12-21)


### Fixed

* **dungeon:** lock the run in every command that changes it ([0250b9f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0250b9f54d9b30d68ca44a3bea7bd3d5355a9e66))
* **dungeon:** lock the run in every command that changes it ([1983a1e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/1983a1e337a53bea7e03ec8555a063f5254bbacc))

## [2.17.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.16.0...v2.17.0) (2026-12-21)


### Added

* **dungeon:** keep a ghost out of the shared fog and still during a fight ([a1f4125](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a1f41252f02761f5cca1bdbf16702b41d2b0bebc))
* **dungeon:** send the players of ghosts to watch the fight ([bd555dd](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/bd555dd225ad9116434e07265db25a0782755365))


### Fixed

* **dungeon:** let two heroes step at the same time ([230a47e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/230a47ed5dc83090168cffd99161ac440cef1d04))
* **dungeon:** simultaneous steps, and ghosts that watch fights ([32280f2](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/32280f223c674dd4e011adc3de7a491e2656a16b))

## [2.16.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.15.0...v2.16.0) (2026-12-20)


### Added

* **dungeon:** give every hero a place, a gate state and a ghost state ([42c8856](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/42c8856e06d43a3dadbdac3b74a8dce7073b2a17))
* **dungeon:** let a member leave a run that goes on for the others ([57c7cce](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/57c7cce5b1d66ec9d07f1b8b9fe8be1b4ab53765))
* **dungeon:** let mobs hunt the nearest of several heroes ([117cfa0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/117cfa0f461a9c410d33177a5d5355d176c9b8a6))
* **dungeon:** move and open chests for the player who sent the command ([b502dab](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b502dab4b03706464bb9a160e158858065f027f7))
* **dungeon:** move each hero on its own and hold it in a timed gate ([ed01dcb](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ed01dcb0a109498f97dab5786df0a33dd595a0ae))
* **dungeon:** per-hero exploration and gate for groups ([db66137](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/db66137d1780d502cef6fccecb0d3ebaa42ac0d0))
* **dungeon:** send the owner of each living hero when a combat opens ([8111c0a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/8111c0a9bef87f94005327018a7315c9ceb53c2a))
* **dungeon:** show every hero and the gate in the run snapshot ([96a993f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/96a993f313aa2eba0eacea4b8f627901decdb82b))
* **dungeon:** store the place of each hero and the gate countdown ([0be3836](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0be3836d031f33a57a398bad793e6c7a2fd59ac9))
* **dungeon:** take the party down when the gate countdown is over ([6742959](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/67429596bbbcace78b53d96c0522c211e46a7f14))
* **dungeon:** tell Rewards who fell and how many started a run ([a01943d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a01943d6830f79fc8cfcb6465baa6ddd533caafb))


### Fixed

* **dungeon:** combine presence and per-hero movement with current combat and reward contracts ([d19a7a3](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d19a7a3effb78de064789118516006535d5c8fe6))
* **dungeon:** push the run to the party when it is abandoned or left ([130d732](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/130d732ef1f58f450c2b6b841431dabf0a4b12a8))
* **dungeon:** reconcile party presence and chest retries with potions and outbox ([3736c51](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/3736c514b01e4c18cc43e05d68d414bc04d182d6))

## [2.15.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.14.0...v2.15.0) (2026-12-18)


### Added

* **dungeon:** let a hero drink a potion during the run ([ac2f6f3](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ac2f6f3fdfecdb8f135bbb95b7641b58356025ad))
* **dungeon:** let a hero drink a potion during the run ([86ea30a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/86ea30a2e296c6a3ab73fe71545b6166a8cae0b4))

## [2.14.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.13.0...v2.14.0) (2026-12-18)


### Added

* **dungeon:** send the dungeon level to Combat ([14557b1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/14557b1f63560233fdef23b050125bf932e59360))
* **dungeon:** send the dungeon level to Combat ([d44bbd9](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d44bbd9ad49a826a72597141967fe187a66c400e))

## [2.13.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.12.0...v2.13.0) (2026-12-17)


### Added

* **hero:** return the gender of the run heroes ([ae89e77](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ae89e77a54100a0e0d59f12c73b8cb75ee23bc60))
* **hero:** return the gender of the run heroes ([6e40be9](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/6e40be99725fea45f6b3d14b6f321159fd1422b5))

## [2.12.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.11.0...v2.12.0) (2026-12-16)


### Added

* **dungeon:** resolve the gateway identity with Player.Contracts 8 ([d475d91](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d475d911463cf704cfcb85e8b46194214a105e9c))
* **dungeon:** return the class of the run heroes ([11c78d4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/11c78d48eaa141302599ad2f1d9fc40aac30a80d))
* **dungeon:** return the class of the run heroes ([32e4293](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/32e42935de3f1ff0dadb6eec6efb2da5b563106c))


### Fixed

* **dungeon:** resolve the chest opener from the authenticated party member ([e33b22f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e33b22ff8775a915a0512af35e8721726ca39033))
* **dungeon:** resolve the chest opener from the authenticated party member ([69ec71a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/69ec71a9521df037ac0df66c9e1a1231094084e6))

## [2.11.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.10.0...v2.11.0) (2026-12-16)


### Added

* **dungeon:** expose AbandonDungeonRun for Player ([d0cfe10](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d0cfe10c27b1fa4b4eaff2e7f8d933c5260cf80a))
* **player:** abandon and resume game ([ecfcdc0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ecfcdc085b56c729e8b51268bd4155d221c617be))


### Fixed

* **dungeon:** defer Player identity lookup and target Dungeon.Contracts 11 ([9eb23ec](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/9eb23ecb9b059253c5cda7675592170d804d2a3a))

## [2.10.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.9.1...v2.10.0) (2026-12-16)


### Added

* **dungeon:** expose the heroes' appearance read from Player ([c232936](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/c232936bbffda9ea8feeef6f8b1bbcd85c82d21f))


### Fixed

* **contracts:** require the generated Dungeon run identity properties ([66b2be7](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/66b2be77588addaf748bbe40def9b1a29d458a6c))
* **contracts:** use the generated Dungeon run identity properties ([01af552](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/01af55243169d056722942d37cbd2bd5933a2b60))
* **dungeon:** list the run heroes in the same order on every load ([b1cc87a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b1cc87a85bcbfc7a94ae03a428b8ebff3221ac23))

## [2.9.1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.9.0...v2.9.1) (2026-12-16)


### Fixed

* **cd:** use the shared workflow that signs the provenance attestation ([3f3de7c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/3f3de7c78102faa0ca57fe50ab6f72409f619145))
* **ci:** use the shared workflow that signs the provenance attestation ([435d9d6](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/435d9d6a6fa9c17f01ed68e3cd4aa87096d08e22))

## [2.9.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.8.1...v2.9.0) (2026-12-15)


### Added

* **dungeon:** persist run levels and publish accepted combat results ([944b10b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/944b10bf581c8a149b7d7557b5aaead5c079eb63))

## [2.8.1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.8.0...v2.8.1) (2026-12-15)


### Fixed

* **security:** remove the hard-coded broker password and the debug image setting ([ddf1edb](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ddf1edb83817b48108dd174746c39c878ac8d71c))
* **security:** remove the hard-coded broker password and the debug image setting ([42d8587](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/42d858787f4514f5e44be235360784828de0571a))

## [2.8.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.7.0...v2.8.0) (2026-12-15)


### Added

* **redis:** Update doc and add tests ([bd87d4a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/bd87d4a2cf8b74c0b15ef9ee16374ebee95dd83c))


### Fixed

* **dungeon:** deduplicate hub moves in PostgreSQL ([24f2a48](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/24f2a485879fda08b5835475e8a0425fff30a97e))

## [2.7.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.6.1...v2.7.0) (2026-12-15)


### Added

* **dungeon:** publish dungeon run starts for the first hero statistic ([7301291](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/7301291f0cd997dd0b5c84aedc06d8efdcfbf6fa))
* **dungeon:** publish the end of the runs for Player ([3780845](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/3780845a9a0143a3d6f8a3108496015aef096a5b))
* **dungeon:** publish the end of the runs for Player ([e67ef05](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e67ef051808081e320227acbb6f44d9aa0f1e7f7))


### Fixed

* **dungeon:** guard the outbox confirmation log ([92d3b15](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/92d3b15f0e1235eb784c5d7a39b8b977f28b33e3))

## [2.6.1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.6.0...v2.6.1) (2026-12-14)


### Fixed

* fix ([0aa86d8](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0aa86d864e55df8c0ff008f9f75dd131bf556162))

## [2.6.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.5.0...v2.6.0) (2026-11-27)


### Added

* **dungeon:** freeze a pack of mobs into one encounter on contact ([03aacb8](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/03aacb88522ec787bc1403165bfa8ec4950cbf64))
* **dungeon:** open the combat after the commit and apply its result ([964d9a1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/964d9a1dd7d7120e345ae8381be9aef00c817da2))
* **dungeon:** report results, retry encounters and keep the party ([11e0e7b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/11e0e7ba385406674a0f37673aa8318b85fc5f32))
* **dungeon:** store encounters and heroes, call Combat over gRPC ([847959b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/847959b5d0dd52c866211c8fe7dfee89d0b67d38))


### Fixed

* **docker:** force build platform to linux/amd64 ([ce56ab1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ce56ab188e893e8a690e818d248f259312df70b2))
* **docker:** force build platform to linux/amd64 ([7f14bf6](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/7f14bf64d161d5259185f48fa920449e8d0b8a7a))
* **dungeon:** honor hero ids on the REST creation in Development only ([8595d3d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/8595d3da1254ad9194328f8c20deb1fdde6ee3bf))


### Performance

* **dungeon:** read the run once per hub command unless a fight waits ([4a88a2c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/4a88a2c5795cc9852b89489a4c85eb60ebc9de02))

## [2.5.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.4.0...v2.5.0) (2026-11-26)


### Added

* **logging:** emit structured container logs ([8573108](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/8573108d4653a4111ef94621f164438dc0332ce2))
* **logging:** emit structured JSON container logs ([34aa67e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/34aa67ec6be2045f80a353650cb18495ef435b83))

## [2.4.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.3.1...v2.4.0) (2026-11-25)


### Added

* **dungeon:** add server-side chest loot opening ([0d4caaa](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0d4caaaf84fc89e46a4a66853efccfaac92fa6e6))
* **dungeon:** debug sandbox to spawn mobs by hand ([1fe6140](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/1fe61406c27f799b221cfea089822642b0605fee))
* **dungeon:** enable the sandbox seed in development only ([ca07be8](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ca07be874b421f0ee4ea5fdf2376a77d1fd6a655))
* **dungeon:** generate a debug sandbox behind a reserved seed ([1dca010](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/1dca01044c4dc631eb0500b1a394d5b502e97505))
* **dungeon:** spawn mobs by hand in the sandbox ([99f9e90](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/99f9e9074617e4bb31c80b8096d6cd312d3e14b6))
* **dungeon:** use UUIDs for generated elements ([911371e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/911371e316f6adcb24008a28e7bd27e399bb87cf))
* **hub:** add the SpawnMob debug command ([3c6ee27](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/3c6ee27a01a9bc046091800c12aa1531b5c9652a))
* **hub:** refuse SpawnMob outside development ([4b57d05](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/4b57d0538a9292804f8d4c22c2d6842da8152287))
* **migrations:** add migration-only command for GitOps jobs ([fba4f31](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/fba4f31f72abef3c7ab136f549465106197c3c5f))


### Fixed

* **docker:** pack Reward contract for local Dungeon build ([153b092](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/153b09269bd7916499add494e0e836b3c14870fe))
* **docker:** pack Reward contract for local Dungeon build ([dafba9f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/dafba9fbfb6522b9e3303aeae6cde5673d1ec264))
* **dungeon:** apply UUID migration in integration tests ([cad52d3](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/cad52d35756d03cb0659668931f40b2b6751d5a8))
* **dungeon:** refuse unparsable directions and kinds in the handlers ([2bf89d9](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/2bf89d9b9467a13a51adb96e3937ab5483e838ce))
* **dungeon:** revalidate cached maps with an ETag ([6d3798a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/6d3798a3def7bc3ba725416752696293ede9f335))
* **dungeon:** revalidate cached maps with an ETag ([138ddf6](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/138ddf677c2abb4b64d4540bdfac4b2468a4bc48))
* **dungeon:** use guid ids for sandbox mobs ([a8b794c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a8b794c51b2e19be486b4ac6c066d58061117fe4))
* **test:** fix the SonarQube warnings ([2763a90](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/2763a908213360c7ebe3064c17d7ab8aad990faf))


### Changed

* **dungeon:** simplify the validator loop and the gRPC local type ([74e9ea6](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/74e9ea6ea2ae19ca8d4634179482d6d7d4f8c0a4))
* **dungeon:** split the floor builder and group the room and floor constructors ([b18ffd7](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b18ffd7533d18f647ef51fc1d3297bb41463e165))
* **dungeon:** split the mob turn into steps ([44d958b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/44d958bc3a2c04e6415337075abe7b2a795ec6d4))

## [2.3.1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.3.0...v2.3.1) (2026-10-22)


### Fixed

* **cd:** publish images through groupe7 Harbor domain ([93b31ea](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/93b31eac97e13d9ffefdcd6b13183317c392542d))
* **cd:** publish through private Harbor 10.4.111.200:18443 ([cc6fc00](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/cc6fc004a27fc836c8f95a99c6067bd20fdbaec6))
* **cd:** publish through private Harbor endpoint ([5849e81](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/5849e81ab424bfdfd667fa85f4c430ff68110435))
* **cd:** use shared workflow with new Harbor endpoint ([5893846](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/5893846020517b73215b6a5b5792929d04f672e1))

## [2.3.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.2.0...v2.3.0) (2026-10-21)


### Added

* **dungeon:** add visited tiles and discovered rooms tracking in DungeonRun ([74d48d1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/74d48d1cd4fecdb2a2110e5d24a0efdb6022254a))
* **dungeon:** add visited tiles and discovered rooms tracking in DungeonRun ([f57efe6](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/f57efe626ff811cba63fc1ce33bb016dcbf29091))

## [2.2.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.1.0...v2.2.0) (2026-10-20)


### Added

* **api:** move hero moves from REST to DungeonHub ([938bc83](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/938bc8341e2587ffa6d7a35ed2f8a248d2246421))
* **hub:** add DungeonHub for run gameplay over SignalR ([e89a6c1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e89a6c125357a1072633060b86c3925ea6042b1b))

## [2.1.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v2.0.0...v2.1.0) (2026-10-20)


### Added

* **api:** expose the mob kind of enemy elements ([a210bff](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a210bff4636f1d4a125d0dae95badcc91fb099dc))
* **api:** expose the mobs of the run ([88cac73](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/88cac736b3706b43a1076b762d25efee09dac10b))
* **generation:** bump the dungeon generator to version 5 ([32a7b98](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/32a7b98e0c598f15013b6c87ea16c50a012dd50d))
* **generation:** give every enemy silhouette a mob kind ([af68acf](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/af68acfc4ad8a60a2c6421645ac24b8717396912))
* **generation:** leave combat-room loot to Reward ([3eb09a4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/3eb09a40bb066cec04ca7b3e40befbd87fa3d528))
* **generation:** leave the boss alone in its room ([c0a863d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/c0a863d61c4b8eecc489fe620864aff4ca9b26ca))
* **generation:** place mob silhouettes procedurally ([961410d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/961410d3d2bca27424474270d7e725db7c02be9b))
* **generation:** typed mob silhouettes placed by the generator ([b7eed46](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b7eed46f855369bedb58b8c8c5fd504b7f7420d9))
* **generation:** validate that only enemies carry a mob kind ([33dc415](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/33dc41583cf0f9e798dfe415f40bd9be0b8a05e6))
* Implement Dungeon Run functionality with gRPC support ([edb7038](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/edb70384d121b3d30bf185e760e4869329175d0b))
* **mobs:** chase the hero once in aggro range ([c0b1e4c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/c0b1e4c1f5af494c0d102db9c9b9ebea328d2ad8))
* **mobs:** configure each mob kind under Dungeon:Mobs ([5de83af](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/5de83af9a283ce717520f29d891f4cf47a2aa54c))
* **mobs:** keep the mobs of the current floor in the run ([e903e1e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e903e1ef62ca7eacc643a4dff11f203a47e11e95))
* **mobs:** kill a mob on contact until Combat exists ([6efdfa4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/6efdfa4a5f7e339ca3901f4a340222963401ca1b))
* **mobs:** let mages jump diagonally to the best tile ([0e2f9c5](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0e2f9c502f6fd1421c1c19a40bb10b312dadb6ea))
* **mobs:** move the mob silhouettes turn by turn ([e67dcf4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e67dcf487dfa941335b34c77270f9f32511f0de1))
* **mobs:** report the mobs killed this turn where they fell ([37f5d1d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/37f5d1d5013c4bbb6b5fdc667543769807d83394))
* **mobs:** start the fight when the hero walks into a mage's glow ([a4ccde5](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a4ccde5b3aca0ff633ba7db70408b9c15ccd41f5))
* **mobs:** teleport mages to an announced tile ([bd67e6a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/bd67e6a41acefdad8646ff1a64c5eb91ea904a51))
* **mobs:** wander or hold the nearest door when idle ([6359112](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/635911214bfc49fe87b1d369e44100ab43d9d533))
* separate package and local Docker builds ([818ddc0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/818ddc0ad67208928e46f30f2dd2384a38326342))
* separate package and local Docker builds ([a2e8507](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a2e850746553a8743cb700c39d81d05a975de376))


### Fixed

* **mobs:** keep the mobs in element order after a reload ([64edd2d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/64edd2df5d34552bec0c405c55fe43ab95cecb8f))


### Changed

* **generation:** drop the enemy spots from the room templates ([cffacb8](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/cffacb8addf75f679ead9452d7ee9c866121ae6f))
* **mobs:** pass the mob rules to every move ([81fe9c2](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/81fe9c2d7aa5d2d36a7876a0d82d8664817c777c))

## [2.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/v1.2.0...v2.0.0) (2026-10-02)


### ⚠ BREAKING CHANGES

* the database is now "dungeon": recreate the local volume.
* rename the presentation, the contracts and the solution to Dungeon
* rename Combat.Infrastructure to Dungeon.Infrastructure
* rename Combat.Application to Dungeon.Application
* rename Combat.Domain to Dungeon.Domain
* **contracts:** release protobuf contracts independently

### Added

* add ef core migration tooling ([b3abca4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b3abca46187ee86de0eda40e2da4ef26ef68e275))
* add ef core migration tooling ([e62b3f1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e62b3f12e77dce1622db927db6ad55cceaf05166))
* add response compression and update sonar exclusions for improved performance ([d9bf6c4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d9bf6c4e499c8895408571fc7bcebfd048e8e559))
* **contracts:** publish protobuf package ([5df7049](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/5df7049dcb876f7f821bc58759f0fef43d7e6ec6))
* **contracts:** release protobuf contracts independently ([d7cefcb](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d7cefcb8b517075887b9f33c90c4262bac64a212))
* **database:** migrate and seed development data ([64a6992](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/64a6992c07c1f7510c39810263a12a688d304c7b))
* **database:** migrate and seed development data ([7c77c8b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/7c77c8bec35cb6dba37568f0c3ba38297bcc6314))
* **dungeon:** add pillars, fences and spike traps ([fd2aaed](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/fd2aaedd487c0ae9cddc902d3b5ca52f2dd968bc))
* **dungeon:** add shareable seeds and a deterministic random generator ([667288d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/667288d1e81f9f24ef5b672b08dafa23eaacb286))
* **dungeon:** create runs, move the hero and take the stairs ([38a3ffa](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/38a3ffa7540867ec22057d4a89968b8432299757))
* **dungeon:** draw rooms from hand-made templates, four floors of ten ([cea9b7e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/cea9b7ed1fc7fcb44b6878d62fb91be33dc1a91b))
* **dungeon:** enhance SpiralRoom template with detailed layout and traps ([35a81b4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/35a81b4850b60c1b194be4d4dbae150da4a7b040))
* **dungeon:** expose the dungeon and dungeon-run endpoints ([aec6475](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/aec6475ae81a85f5b6bf826db7700be00f72e923))
* **dungeon:** generate forty connected rooms from a seed ([d66b0ac](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d66b0ac942cde88522ec66fd3d60e93d94f422ba))
* **dungeon:** introduce room rarity system and enhance room templates ([f4de92f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/f4de92fdaca5ee0c4d269c8937a2dd04fcdab5a8))
* **dungeon:** lock the stairs behind the gate of each floor boss ([852dfef](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/852dfefcec554390b1dcdf0b99a00713634edef5))
* **dungeon:** model dungeons, floors, rooms and elements ([a2444b4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a2444b400596934fce9457e8061a3d55289ab9a1))
* **dungeon:** move the hero one tile per turn in a dungeon run ([97a4b5e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/97a4b5e530cf2da6bc9f99985b6bad32804702a1))
* **dungeon:** persist dungeon runs and cache generated dungeons ([dc5ac31](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/dc5ac31daeb400f77d76bc11542748b8a74db1e3))
* **dungeon:** read the map and the cells of a known seed ([b5eda4a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b5eda4a08cc0113d9c40e833a97ddf187d3d971d))
* **dungeon:** vary room sizes and carve room layouts ([9327fcf](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/9327fcf80de7cb8c0049c299bf1984bce8f725b2))
* enforce command transaction boundary ([4096387](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/40963875235dde96cbfbe0d22352baf86f1d5255))
* enforce command transaction boundary ([8bbedf6](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/8bbedf6877115ad15cc7455e50cf2946f1c05750))
* **grpc:** add infrastructure player client ([00a2531](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/00a2531a16d93773e7bed45485eefc608314030a))
* **grpc:** expose player service internally ([b374c80](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b374c80622924deaa333dabc33f350175f8b1e88))
* **grpc:** propagate correlation IDs ([ff71dde](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ff71ddebda9e7b6db5b0e72a3142e56a216987cd))
* **grpc:** propagate correlation IDs ([d31b1af](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d31b1af279eff3836148f0ed3f54882094b045b3))
* Mise en place d'un exemple de service GRPC client et serveur ([550c759](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/550c759e0f5de9d7d8cebb07b2f489016918cb07))
* **openapi:** persist user ID in Scalar ([9ec7b32](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/9ec7b3256facc8f14894a1c4f32cef252c3a78f8))
* **openapi:** persist user ID in Scalar ([f837244](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/f837244c80f77f5e8b929a72fe761a834094fc0c))
* publish player created events through RabbitMQ ([40727b6](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/40727b6125a422e1cbbeefaab2d17520c4ce2650))
* publish player created events through RabbitMQ ([cccf22e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/cccf22eebfad251aee42150c4ba83fea8879c20c))
* **template:** complete database and integration examples ([a3ed989](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a3ed989b90febd9633a06bcddb733393524ba06d))


### Fixed

* address the Sonar findings in the presentation and domain layers ([#13](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/issues/13)) ([9e6d9bf](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/9e6d9bfb105c393a2ae62989da2f98ba52cf7774))
* **api:** allow local frontend origins through CORS in Development ([8c159fa](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/8c159fae7be02399360b18b0d55ff9f2bfcafbc7))
* **ci:** pin reusable workflow revision ([73e6cb8](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/73e6cb8007b93288b97e9f48c897fc043ff2ea4a))
* **ci:** provision PostgreSQL for Sonar tests ([125c52a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/125c52ae5fd0a7e76ff4ada9089b6a19d3ab1b50))
* **database:** add dungeon migration workflow ([07a46b5](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/07a46b5b0df23d5db04b6e29ffb1bd30580b0604))
* **database:** retain migration workflow ([791644c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/791644c7e7669605c7c753b87d1816502d6568e5))
* **docker:** include dockerignore in application project ([fdedfc4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/fdedfc42df92463c9fed47d76c222c3f11911dde))
* **docker:** include dockerignore in application project ([6014816](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/60148164bcc39252c68ae46fc06e1f96d68d9e84))
* docs Dockerfile ([e78fce3](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e78fce3ed74fea003d0fddbee8355f4812bbf629))
* **generation:** put Landing stairs at the far end and update golden master ([eb3f52c](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/eb3f52c9ac2d6cc057a3063c468ed112d469c550))
* Hardening the Dockerfile ([da3e4bc](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/da3e4bc3dde19fc838683033d406591977f3cc48))
* Hardening the Dockerfile ([ffa2502](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ffa250294b8bb891e3378ba64891c6e392a6893e))
* make the Docker image build, and add a compose stack to run it ([#14](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/issues/14)) ([aa20e81](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/aa20e81a4f3f695e4dd66f2a9e648bf4e29869b3))
* run the container as the unprivileged app user ([#8](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/issues/8)) ([894be3f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/894be3fe28e64218726b2dbc2e2bccb7efb9846b))
* Update Dockerfile ([da3e4bc](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/da3e4bc3dde19fc838683033d406591977f3cc48))
* Update Dockerfile ([ffa2502](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ffa250294b8bb891e3378ba64891c6e392a6893e))


### Changed

* **api:** write problem details in one place ([c271378](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/c271378e67894e2aa98b5670a290c9bce2c3dff5))
* **api:** write problem details in one place ([e755993](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e755993d25f1e60fd192e316e2ce9b00079269b4))
* **dungeon-run:** share run lookup across handlers ([52d497a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/52d497a9fcf6d3ca6893f36e38869d39cda09660))
* **dungeon-run:** share run lookup across handlers ([e4c1d96](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/e4c1d962aa51ec174722c1662241b02534f5468d))
* **dungeon:** rename the Dungeon entity to GeneratedDungeon ([cd11b97](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/cd11b9711bd2f2c5d2efe5b91ee14cbf40b6f69e))
* **dungeon:** replace stairs with gates and add room templates ([9c6e494](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/9c6e494fe4711503836dd2dd6a9a53b2f81841d1))
* **dungeon:** replace stairs with gates and add room templates ([5355d1a](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/5355d1ac0d62b91389a390222d2b460cdd2024a9))
* improve code readability by formatting multi-line statements ([3877e09](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/3877e09bea308c2e02e80636e5a590d35b971390))
* rename Combat.Application to Dungeon.Application ([b00a77f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/b00a77f9c704e8f4486a36dc41b7405984f06301))
* rename Combat.Domain to Dungeon.Domain ([eddad39](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/eddad39d37dcc098e82bf858bd102932d92916d4))
* rename Combat.Infrastructure to Dungeon.Infrastructure ([0b71afb](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0b71afb80e48d542f6ccf774f186db6271683d1c))
* rename the presentation, the contracts and the solution to Dungeon ([0ddb904](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0ddb9041bcb768601c10823d6d7869a2a9ab156c))
* simplify exception handling by consolidating response writing logic ([9596cda](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/9596cda2c38ad8f8f04676604886d570fb9683c0))
* simplify validation behavior and startup wiring ([fe65f35](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/fe65f3581e428126cade04053983958d8473dd3d))
* simplify validation behavior and startup wiring ([5fb24fd](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/5fb24fd46a473084f6b98a65dbe20d5a5c2786bf))


### Build

* rename the database, broker exchange and CI jobs to dungeon ([f9804df](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/f9804dff3deb229ba9218d0932eb74a91fd0f4a2))

## [1.2.0](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/v1.1.0...v1.2.0) (2026-09-27)


### Added

* **database:** migrate and seed development data ([64a6992](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/64a6992c07c1f7510c39810263a12a688d304c7b))
* **database:** migrate and seed development data ([7c77c8b](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/7c77c8bec35cb6dba37568f0c3ba38297bcc6314))
* **grpc:** propagate correlation IDs ([ff71dde](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/ff71ddebda9e7b6db5b0e72a3142e56a216987cd))
* **grpc:** propagate correlation IDs ([d31b1af](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/d31b1af279eff3836148f0ed3f54882094b045b3))
* **openapi:** persist user ID in Scalar ([9ec7b32](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/9ec7b3256facc8f14894a1c4f32cef252c3a78f8))
* **openapi:** persist user ID in Scalar ([f837244](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/f837244c80f77f5e8b929a72fe761a834094fc0c))
* **template:** complete database and integration examples ([a3ed989](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/a3ed989b90febd9633a06bcddb733393524ba06d))


### Fixed

* **ci:** provision PostgreSQL for Sonar tests ([125c52a](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/125c52ae5fd0a7e76ff4ada9089b6a19d3ab1b50))
* **database:** retain migration workflow ([791644c](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/791644c7e7669605c7c753b87d1816502d6568e5))
* **docker:** include dockerignore in application project ([fdedfc4](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/fdedfc42df92463c9fed47d76c222c3f11911dde))
* **docker:** include dockerignore in application project ([6014816](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/60148164bcc39252c68ae46fc06e1f96d68d9e84))

## [1.1.0](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/v1.0.0...v1.1.0) (2026-09-23)


### Added

* add ef core migration tooling ([b3abca4](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/b3abca46187ee86de0eda40e2da4ef26ef68e275))
* add ef core migration tooling ([e62b3f1](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/e62b3f12e77dce1622db927db6ad55cceaf05166))
* enforce command transaction boundary ([4096387](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/40963875235dde96cbfbe0d22352baf86f1d5255))
* publish player created events through RabbitMQ ([40727b6](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/40727b6125a422e1cbbeefaab2d17520c4ce2650))
* publish player created events through RabbitMQ ([cccf22e](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/cccf22eebfad251aee42150c4ba83fea8879c20c))

## [1.0.0](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/v0.1.1...v1.0.0) (2026-09-22)


### ⚠ BREAKING CHANGES

* **contracts:** release protobuf contracts independently

### Added

* **contracts:** publish protobuf package ([5df7049](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/5df7049dcb876f7f821bc58759f0fef43d7e6ec6))
* **contracts:** release protobuf contracts independently ([d7cefcb](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/d7cefcb8b517075887b9f33c90c4262bac64a212))
* **grpc:** add infrastructure player client ([00a2531](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/00a2531a16d93773e7bed45485eefc608314030a))
* **grpc:** expose player service internally ([b374c80](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/b374c80622924deaa333dabc33f350175f8b1e88))
* Mise en place d'un exemple de service GRPC client et serveur ([550c759](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/550c759e0f5de9d7d8cebb07b2f489016918cb07))

## [0.1.1](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/v0.1.0...v0.1.1) (2026-09-05)


### Fixed

* run the container as the unprivileged app user ([#8](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/issues/8)) ([894be3f](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/894be3fe28e64218726b2dbc2e2bccb7efb9846b))
