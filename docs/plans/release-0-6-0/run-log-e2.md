# Run log — e2 (plik i linia migracji, SARIF w GitHubie)

- 2026-12-21: branch `feat/release-0-6-0-e2` od `feat/release-0-6-0-e1`, po zielonym `verify` i CI etapu e1 (583 testy w obu miejscach). Plan i Run log e1 są w tej gałęzi, a nie w gałęzi domyślnej, bo etapy są układane jeden na drugim.
- 2026-12-21: fixture'y (`dotnet-ef` 10.0.2): `CreateOrderRemarksIndex` (aktywne znalezisko MC0003) i `CreateOrderSequenceIndexAcknowledged` (MC0003 zaakceptowane z powodem, atrybut dopisany ręcznie).
- 2026-12-21: próby wgrania SARIF robi jeden tymczasowy przebieg workflow przed zmianą kodu: plik w dzisiejszej postaci (próba 0), plik z adresem spoza repozytorium (próba 5) i plik z lokalizacją dopisaną przez `jq` (próby 1–3). Dzięki temu warianty decyzji 4 są znane, zanim powstanie kod. Kroki tymczasowe znikają w tym samym etapie.
- 2026-12-21: wyniki prób wgrania na PR #7 (przebieg Actions 50919318557, `upload-sarif` 4.39.7, 25 wyników):

  | Próba | Plik | Wynik |
  |---|---|---|
  | 0 | bez `physicalLocation` | odrzucony w całości: `Code Scanning could not process the submitted SARIF file: locationFromSarifResult: expected a physical location`, raz na każdy wynik |
  | 1 | każdy wynik z adresem względnym, `%SRCROOT%` i `startLine` | przyjęty bez błędu i ostrzeżenia, analiza na `refs/pull/7/merge`; kroki naprawcze z próby 4 nie były potrzebne |
  | 2 | nowe znalezisko w pliku z diffu PR | komentarz `github-advanced-security` przy linii 13 pliku migracji, także bez analizy dla `master` |
  | 3 | dwa wyniki z `suppressions` | oba są otwartymi alertami, więc GitHub nie czyta tego pola; zaakceptowane znaleziska przechodzą do `toolExecutionNotifications` |
  | 5 | jeden wynik z adresem `file:///app/App/Migrations/X.cs` | przyjęty; alert jest otwarty i pokazuje ten adres, więc zostaje wariant 3 mapowania z adresem `file://` i notatką |

  Alerty bez `shortDescription` mają pusty tytuł („MigrationGuard / ”), więc opisy reguł są potrzebne, choć GitHub ich nie wymusza.
- 2026-12-21: kontrola „MigrationGuard” na PR jest czerwona zgodnie z planem („4 new alerts including 4 errors”), bo PR dodaje celowo złe fixture'y.
- 2026-12-22: testy najpierw: 104 nowe albo zmienione przebiegi padły na asercjach (Core 36, Testing 1, EF 11 1, Tool 22 na każdy z trzech runtime'ów); po implementacji 704 zielone.
- 2026-12-22: decyzje w ramach planu, bez źródła wprost:
  - miejsce wywołania z ramki stosu tłumaczy na linię własny odczyt PDB przez `System.Reflection.Metadata`, a nie `StackFrame.GetFileLineNumber`. Jeden mechanizm obsługuje wtedy linie operacji i zapas, a uszkodzone PDB nie ma drugiej drogi do analizy;
  - gdy `Up` wywołuje `base.Up`, operacja klasy bazowej wskazuje plik klasy bazowej, tak samo jak przy samym dziedziczeniu;
  - wartości `Title` i `Summary` reguł są publiczne w `RuleDocs`, bo SARIF powstaje w osobnym zestawie; test porównuje tytuły z nagłówkami stron reguł;
  - fixture EF 11 ma `DebugType` `embedded`, więc druga dozwolona postać symboli jest sprawdzana w każdym przebiegu testów.
- 2026-12-22: istniejący test `Render_SuppressedFindings_AppearAsSarifSuppressedResults` zmienił się w `…_AreNotificationsNotResults`, bo próba 3 wybrała ten wariant decyzji 4.
- 2026-12-22: próby odporności na spakowanym i zainstalowanym narzędziu, fixture'y PostgreSQL: zwykły build, bez PDB, PDB wbudowane, `ContinuousIntegrationBuild=true` (ścieżki `/_/…`), uruchomienie z podkatalogu i `DOTNET_TieredCompilation=0`. Wszędzie kod 1 i identyczne znaleziska; linii `at:` jest 23, a bez PDB 0.
- 2026-12-22: `code-review` (high): 3 uwagi. Naprawione: test lokalizacji na EF Core 10 i komentarz workflow niezgodny z próbą 5. Zostaje do raportu starszy błąd: wyjątek MC0003 dla nowej tabeli nie porównuje schematu (`CreateIndexRule.cs`).
- 2026-12-22: `security-review`: brak podatności. Obserwacja o niskiej wadze naprawiona: ścieżka z symboli jest najpierw porównywana z katalogiem repo jako tekst, bo na Windows sama normalizacja ścieżki sieciowej z `~` może odpytać serwer. Zapytania sieciowego nie odtwarzano, więc nie ma na nie testu.
- 2026-12-22: `simplify`. Wprowadzone: `AnalysisResult` jako rekord (mapowanie ścieżek przez `with` nie zgubi przyszłego pola), jedna lista komunikatów dla SARIF i stderr, prostsze `UpMethod` i `UpSymbols`, workflow buduje tylko narzędzie i fixture'y, uproszczone testy. Pominięte:
  - wspólne formatowanie linii `at:` i potwierdzeń: układ tekstu był powielony wcześniej, a pomocnik poszerzałby publiczne API dla jednej interpolacji;
  - usunięcie kontroli ścieżek z workflow: plan jej wymaga i sprawdza plik, który naprawdę trafia do GitHub;
  - osobny typ dla ścieżki względnej, której nie ma w repo (nietypowy `PathMap`): SARIF nie ma dla niej lepszego adresu, a raport i tak dostaje uwagę o plikach spoza repo.
- 2026-12-22: testy z `DOTNET_TieredCompilation=0` (Core, EF 11) zielone. Migracje testowe, które na końcu wołają pomocnika, czytają potem właściwość, bo w tym trybie runtime usuwa ramkę `Up`; ten przypadek opisuje ADR-005.
