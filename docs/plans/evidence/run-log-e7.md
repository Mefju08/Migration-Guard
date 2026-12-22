# Run log — e7 (README, nota wydania 0.7.0, wersja)

- 2026-12-22: branch `feat/release-0-7-0` od `fix/mc0001-required-column`, który stoi na `feat/evidence-e6`. Kolejność scalania: [PR 19](https://github.com/Mefju08/Migration-Guard/pull/19) (e5b), [PR 22](https://github.com/Mefju08/Migration-Guard/pull/22) (e6), [PR 24](https://github.com/Mefju08/Migration-Guard/pull/24) (rada MC0001), potem e7.
- 2026-12-22, dodatkowy PR przed e7 (prośba sesji prowadzącej): rada MC0001 wykonana dosłownie psuła wdrożenie, gdy wymagana kolumna nie miała wartości domyślnej w bazie. Osobny PR stoi na e6, a nie obok, bo oba zmieniają README i strony reguł. Pełny pomiar i osobna reguła należą do planu `release-context`.
- **2026-12-22, wydanie czeka na właściciela:** `gh release list` pokazuje 0.6.0 jako szkic (`Draft`), a „Latest” to 0.4.0. Tag `v0.7.0` powstaje dopiero po publikacji 0.6.0.

## Różnice względem planu

- Plan chciał w sekcji „Providers” zdania, że MC0005 i MC0013–MC0016 milczą na SQL Server, a MC0012 na MySQL. Po e2 i e5b to nieprawda: na SQL Server milczą tylko MC0016 i MC0018, a MC0012 zgłasza na MySQL od wersji 8. README opisuje obecne zachowanie.
- Odnośnik do macierzy dostały jeszcze strony MC0001 i MC0002. MC0007–MC0010, MC0016 i MC0017 nie twierdzą niczego o blokadzie zmierzonej w macierzy, więc osobnego odnośnika nie mają (MC0007 linkuje do części o transakcjach).

## Decyzje

- Z README zniknęła sekcja „Parity with strong_migrations”, bo README nie zestawia narzędzia z innymi. Zostało jedno zdanie o pierwowzorze (decyzja właściciela z 2026-12-20, plan `release-0-4-0`). To, co z tej sekcji mówiło o samym narzędziu, jest w „Limits”.
- **Błąd w README sprzed tego etapu:** po `dotnet tool install --global` polecenie `dotnet migration-check` nie istnieje. Działa `migration-check`, a forma z `dotnet` tylko dla narzędzia lokalnego z manifestem. Sprawdzone na zainstalowanej paczce w obu wariantach. Poprawione są README, przykłady CI, SPEC, opis paczki i komentarz w pliku baseline. Zmiana nazwy polecenia na `dotnet-migration-check` odrzucona: przerwałaby działające pipeline'y, a niczego nie dodaje.
- Klucz `edition` jest opisany w tabeli konfiguracji, w „Providers” i w kroku po aktualizacji w nocie, bo bez niego rady na SQL Server są podwójne.
- Nota dzieli zmiany łamiące na takie, przez które build może zacząć padać, przestać padać, i takie, po których znalezisk jest mniej. Źródła: „Zgodność wstecz” w dziennikach e2–e6, Run log planu `corpus-fixes` i porównanie publicznych członków z tagiem `v0.6.0`.

## Sprawdzenia

- Cztery paczki 0.7.0 zbudowane lokalnie. Narzędzie zainstalowane z paczki, z osobną pamięcią podręczną NuGet, i uruchomione na fixture'ach: PostgreSQL 23 znaleziska w 17 z 25 migracji (kod 1), SARIF z 23 znaleziskami, z których każde wskazuje istniejący plik; SQL Server z edycją `enterprise`, `standard` i błędną (kod 2); Pomelo, Microting i Oracle wykryte jako MySQL; projekt web.
- Przykłady z README, czyli własna reguła, uruchomienie silnika i `MigrationCheck.Assert`, skompilowane i uruchomione z paczki `MigrationGuard.Testing` 0.7.0. Tekst przykładowych raportów pochodzi z tych uruchomień, a skrócony jest tylko katalog i długie rady.
- 89 odnośników do plików i sekcji repo w README, nocie, SPEC, notatkach, ADR i na stronach reguł prowadzi do istniejących miejsc.

## Przegląd i oddanie

- 2026-12-22, `code-review` (high): sześć uwag do dokumentacji, wszystkie naprawione. Najważniejsza: nota wymieniała nowe zgłoszenie MC0003 jako ostrzeżenie, a na PostgreSQL to Error. Pozostałe: wyjątki od milczenia dla nowych tabel, zakres MC0007 i MC0003 na EF Core 9, wersja Microting, rodzaje wyjątków z `Down`, nazwa polecenia w ADR-002 i ADR-003. Jedna uwaga szła za daleko: mówiła też o nowej tabeli, która przejmuje nazwę starej. W kodzie (`Ops.OnExistingTables`) nie ma tu nowego zgłoszenia względem 0.6.0, więc nota wymienia tylko tabelę o tej samej nazwie w innym schemacie.
- 2026-12-22, `claims-checker`: 23 twierdzenia z noty i README, 17 potwierdzonych, sześć za szerokich. Trzy zdania noty zawężone (MC0005 bez nazwanego typu, MC0009, MC0010), wyjątki dla nowych tabel były już poprawione po `code-review`, a dwa zastrzeżenia dotyczyły sformułowań, których w tekście nie ma.
- 2026-12-22, porządki (`simplify`): krótszy opis edycji i providera Oracle, usunięte powtórzenie o MC0003. **Przyczyna nieaktualnego przykładu w README:** nikt go nie porównywał z wynikiem narzędzia. Robi to teraz test `Run_AgainstFixtures_PrintsWhatTheReadmeShows`, który na poprzednim README pada. Obejmuje liczby, poziomy, treść rad i numer wersji w odnośnikach, więc wydanie z niezmienionym README nie przejdzie testów. Odrzucone: test tabeli poziomów, bo wymagałby parsowania prozy; płytkie pobieranie w przykładzie CI, bo przykład jest starszy, a zamiennika nikt nie uruchomił; usunięcie z noty poleceń weryfikacji, bo mają je wszystkie noty.
- 2026-12-22, `security-review`: pominięty. Etap zmienia dokumentację, numer wersji, opis paczki, komentarz w pliku baseline i jeden test.
- 2026-12-22, `verify`: build Release 0 ostrzeżeń; 1622 testy zielone w 8 przebiegach, 0 pominiętych, bez Dockera; cztery paczki 0.7.0. `dotnet format` na Windows zgłasza tylko znane miejsca z końcami linii (chce CRLF wbrew `.gitattributes`).

## Zgodność wstecz

- `SAFE`: reguły, API, konfiguracja, opcje i kody wyjścia bez zmian względem PR 24. Zmienia się komentarz w nowo zapisanym pliku baseline.
- `RISKY`: numer wersji 0.7.0. Zmiany łamiące całego wydania wymienia `docs/releases/v0.7.0.md`.
