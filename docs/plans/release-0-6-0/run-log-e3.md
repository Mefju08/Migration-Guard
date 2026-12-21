# Run log e3: zaufanie do paczek (punkt 6 bez README)

Branch `feat/release-0-6-0-e3` od `feat/release-0-6-0-e2`. PR idzie do `master` i jest scalany po PR etapu e2, przez merge commit.

- 2026-12-22: start po zielonym CI etapu e2 (704 testy). Zadanie sesji ustawia etapy jeden na drugim, choć plan pozwala scalić e3 w dowolnej chwili.
- 2026-12-22: decyzje w ramach planu, bez źródła wprost:
  - polecenie SBOM i jego kontrola są w jednym skrypcie `.github/scripts/create-sboms.sh`, którego nie ma na liście plików etapu. Plan wymaga tej samej komendy w CI i w wydaniu, a dwie kopie mogłyby się rozjechać. Kontrola działa więc także przy wydaniu;
  - skrypt odrzuca też SBOM, w którym składnik `MigrationGuard.*` ma inną wersję niż paczka. To błąd z próby opisanej w planie (0.5.0 przy wydaniu 0.6.0);
  - workflow wydania sprawdza postać tagu, a wersja i klucz trafiają do poleceń przez zmienne środowiskowe, nie przez wklejenie wyrażenia do skryptu. Nota jest sprawdzana przed budowaniem, żeby jej brak wyszedł od razu;
  - istnienie Release sprawdza lista wydań, a nie `gh release view`, bo przy tym drugim błąd sieci wyglądałby jak brak wydania;
  - domyślne uprawnienia workflow są puste, każde zadanie dostaje tylko swoje.
- 2026-12-22: próby lokalne:
  - skrypt po `restore` z 0.6.0: kod 0, cztery pliki z `serialNumber`; po `restore` z 0.5.0 i wydaniu 0.6.0: kod 1 na `MigrationGuard.Core`. Lokalnie `jq` zastępował zgodny `gojq`; prawdziwy `jq` sprawdza CI;
  - `MigrationGuard.Tool` wymienia `System.CommandLine` 2.0.0, a `MigrationGuard.Annotations` tylko `NETStandard.Library` i `Microsoft.NETCore.Platforms`;
  - kroki wyjęte z `release.yml`: tagi `v0.6.0` i `v1.0.0-rc.1` przechodzą, `v0.6`, `vnext` i tag z `$(…)` nie; brak noty i pusta nota przerywają; istniejące wydanie albo szkic dla tagu przerywa;
  - polecenia tworzącego szkic nie uruchamiano: w próbie zastąpiło je `echo`. Atestacji, publikacji i szkicu nie da się sprawdzić bez tagu.
- 2026-12-22, odejście od planu: atestacje robi osobne zadanie `attest`, więc zadań jest cztery, a nie trzy. Plan dawał `id-token: write` budowaniu. Przegląd bezpieczeństwa pokazał, że polityka na nuget.org ufa każdemu zadaniu tego workflow, więc kod uruchamiany przy budowaniu (paczki, testy, narzędzie SBOM) mógłby sam pobrać klucz do publikacji. Budowanie ma teraz tylko `contents: read`. Skutek dla właściciela się nie zmienia: błąd atestacji nadal zatrzymuje wydanie przed publikacją.
- 2026-12-22: `code-review` (high): 2 uwagi. Naprawiona: zmienna `VERSION` byłaby też właściwością MSBuild, więc nazywa się `RELEASE_VERSION`. Do raportu: `ci.yml` nie ma bloku `permissions`. To stan sprzed zmiany, a domyślne uprawnienia repo to odczyt.
- 2026-12-22: `security-review`: brak podatności. Poza wydzieleniem atestacji doprecyzowane zdanie o bazie w `SECURITY.md`. Przypięcie akcji do SHA plan odkłada do osobnej poprawki.
- 2026-12-22: `simplify`: skrypt SBOM sam przywraca narzędzie i porównuje swoją listę paczek z tym, co spakowano, więc piąta paczka bez SBOM zatrzyma CI. Artefakt nazywa się `nuget-packages`, bez wersji. Pominięte: wspólna akcja budowania dla CI i wydania oraz wersja ustawiana w `Directory.Build.props` ze zmiennej, bo to przebudowa istniejących kroków poza zakresem etapu.
- 2026-12-22: ponowny `security-review` po wydzieleniu zadania `attest`: budowanie nie ma już drogi do tokenu OIDC, nowych podatności brak.
- 2026-12-22: `verify`: build bez ostrzeżeń, 704 testy zielone. Kodu C# etap nie zmienia, więc formatowanie nie dotyczy.
