# Changelog

## [14.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v13.0.0...contracts-v14.0.0) (2026-12-25)


### Added

* **contracts:** expose authoritative combat timing and defeated dungeon elements ([6c0db03](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/6c0db0340220cefa4521ad5bc33669c210218b0e))


### Fixed

* **dungeon:** tie inventory and exploration evidence to the run ([ed320cc](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ed320ccbd2576c25e16462a8b1d8565d20248ec8))

## [13.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v12.0.0...contracts-v13.0.0) (2026-12-24)


### Added

* **dungeon:** figer le groupe de départ et les preuves de fin de combat et de partie ([a65a529](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a65a5293054a2dfee16185f9d2ea6135d6b45c6d))
* **dungeon:** tracer l’exploration et clôturer les preuves du lot C ([28555d1](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/28555d162e81977438a39077df8da6ced8246d3c))
* record exploration actions and close run evidence through the outbox ([d0c8c81](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d0c8c817d0ee6ebaf46200b8f27edf53e026c258))
* retain the initial party, combat acceptance and final hero evidence ([4af9d63](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/4af9d63ef231c7144f0f0f272b6270af663986e6))

## [12.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v11.0.0...contracts-v12.0.0) (2026-12-20)


### Added

* **dungeon:** let a member leave a run that goes on for the others ([57c7cce](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/57c7cce5b1d66ec9d07f1b8b9fe8be1b4ab53765))
* **dungeon:** per-hero exploration and gate for groups ([db66137](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/db66137d1780d502cef6fccecb0d3ebaa42ac0d0))
* **dungeon:** tell Rewards who fell and how many started a run ([a01943d](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a01943d6830f79fc8cfcb6465baa6ddd533caafb))

## [11.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v10.0.0...contracts-v11.0.0) (2026-12-16)


### Added

* **dungeon:** expose AbandonDungeonRun for Player ([d0cfe10](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/d0cfe10c27b1fa4b4eaff2e7f8d933c5260cf80a))
* **player:** abandon and resume game ([ecfcdc0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/ecfcdc085b56c729e8b51268bd4155d221c617be))


### Fixed

* **dungeon:** defer Player identity lookup and target Dungeon.Contracts 11 ([9eb23ec](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/9eb23ecb9b059253c5cda7675592170d804d2a3a))

## [10.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v9.0.0...contracts-v10.0.0) (2026-12-16)


### Fixed

* **contracts:** require the generated Dungeon run identity properties ([66b2be7](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/66b2be77588addaf748bbe40def9b1a29d458a6c))
* **contracts:** use the generated Dungeon run identity properties ([01af552](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/01af55243169d056722942d37cbd2bd5933a2b60))

## [9.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v8.0.0...contracts-v9.0.0) (2026-12-15)


### Added

* **dungeon:** persist run levels and publish accepted combat results ([944b10b](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/944b10bf581c8a149b7d7557b5aaead5c079eb63))
* **dungeon:** persist run levels and publish accepted combat results for progression ([7d2bc9f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/7d2bc9f3fdceef2e30a57c96e39013fe5eabba77))

## [8.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v7.0.0...contracts-v8.0.0) (2026-12-15)


### Added

* **dungeon:** publish dungeon run starts for the first hero statistic ([7301291](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/7301291f0cd997dd0b5c84aedc06d8efdcfbf6fa))

## [7.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v6.0.0...contracts-v7.0.0) (2026-12-14)


### Fixed

* fix ([0e5d42f](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0e5d42fdb96137e758faccaf7a8471aeb445bd78))

## [6.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v5.0.0...contracts-v6.0.0) (2026-11-27)


### Added

* **contracts:** add ReportCombatResult to the Dungeon contract ([7507cea](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/7507cea83a953ce878c2697c9efc78ad9fb552d6))

## [5.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v4.0.0...contracts-v5.0.0) (2026-11-25)


### Added

* **dungeon:** add server-side chest loot opening ([0d4caaa](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0d4caaaf84fc89e46a4a66853efccfaac92fa6e6))
* **dungeon:** integrate Reward chest loot contract ([a29c5b4](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/a29c5b48257aae4497cf51eaae06ab27811e7f79))
* **dungeon:** use UUIDs for generated elements ([911371e](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/911371e316f6adcb24008a28e7bd27e399bb87cf))

## [4.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v3.0.0...contracts-v4.0.0) (2026-10-20)


### Added

* Implement Dungeon Run functionality with gRPC support ([edb7038](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/edb70384d121b3d30bf185e760e4869329175d0b))

## [3.0.0](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/compare/contracts-v2.0.0...contracts-v3.0.0) (2026-10-02)


### ⚠ BREAKING CHANGES

* rename the presentation, the contracts and the solution to Dungeon

### Changed

* rename the presentation, the contracts and the solution to Dungeon ([0ddb904](https://github.com/ProjectLanternDI3P1P2/dungeon-backend/commit/0ddb9041bcb768601c10823d6d7869a2a9ab156c))

## [2.0.0](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/contracts-v1.0.0...contracts-v2.0.0) (2026-09-23)


### Added

* publish player created events through RabbitMQ ([40727b6](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/40727b6125a422e1cbbeefaab2d17520c4ce2650))
* publish player created events through RabbitMQ ([cccf22e](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/cccf22eebfad251aee42150c4ba83fea8879c20c))

## 1.0.0 (2026-09-22)


### ⚠ BREAKING CHANGES

* **contracts:** release protobuf contracts independently

### Added

* **contracts:** publish protobuf package ([5df7049](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/5df7049dcb876f7f821bc58759f0fef43d7e6ec6))
* **contracts:** release protobuf contracts independently ([d7cefcb](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/d7cefcb8b517075887b9f33c90c4262bac64a212))
* Mise en place d'un exemple de service GRPC client et serveur ([550c759](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/550c759e0f5de9d7d8cebb07b2f489016918cb07))

## Changelog

All notable changes to the Protocol Buffer contracts are documented in this file.

Contract releases use the form `Vn` (`n.0.0` in the NuGet package and the
`contracts-vn.0.0` Git tag). A release is created only when files under
`Combat.Contracts/` change.
