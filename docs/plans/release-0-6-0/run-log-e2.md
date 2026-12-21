# Run log — e2 (plik i linia migracji, SARIF w GitHubie)

- 2026-12-21: branch `feat/release-0-6-0-e2` od `feat/release-0-6-0-e1`, po zielonym `verify` i CI etapu e1 (583 testy w obu miejscach). Plan i Run log e1 są w tej gałęzi, a nie w gałęzi domyślnej, bo etapy są układane jeden na drugim.
- 2026-12-21: fixture'y (`dotnet-ef` 10.0.2): `CreateOrderRemarksIndex` (aktywne znalezisko MC0003) i `CreateOrderSequenceIndexAcknowledged` (MC0003 zaakceptowane z powodem, atrybut dopisany ręcznie).
- 2026-12-21: próby wgrania SARIF robi jeden tymczasowy przebieg workflow przed zmianą kodu: plik w dzisiejszej postaci (próba 0), plik z adresem spoza repozytorium (próba 5) i plik z lokalizacją dopisaną przez `jq` (próby 1–3). Dzięki temu warianty decyzji 4 są znane, zanim powstanie kod. Kroki tymczasowe znikają w tym samym etapie.
