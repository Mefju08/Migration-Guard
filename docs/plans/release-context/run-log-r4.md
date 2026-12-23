# Run log: r4 (porównanie z wydaniem w paczce testowej)

- 2026-12-23: branch `feat/release-context-r4` od `feat/release-context-r3` (`837f217`), bo PR etapu r3 czeka na tag. **PR scalać po PR etapu r3, a całość po tagu `v0.8.0`.** Do tego czasu widać w nim też commity r3.

## Decyzje, których plan nie rozstrzygał

- 2026-12-23, repozytorium to katalog wokół `AppContext.BaseDirectory`, czyli katalogu z zestawem testów, a nie katalog bieżący. Katalog bieżący zależy od programu uruchamiającego testy. Zestaw skopiowany poza repozytorium kończy się błędem gita, a komunikat podaje katalog, w którym git działał; dotyczy to także CLI.
- 2026-12-23, `o.Report` dostaje raport z każdego `Assert` i `Analyze`, także przed wyjątkiem. Plan mówi „pełny raport zawsze”, a warunek „tylko udany” kazałby pamiętać, kiedy raportu nie ma.
- 2026-12-23, gdy `Assert` pada przez wątpliwość, wyjątek dopisuje do raportu, dlaczego zwykły Warning zatrzymał test i jak go przepuścić. Bez tego raport mówi „0 error(s)”, a test jest czerwony. Ten sam tekst dostaje `o.Report`.
- 2026-12-23, pusty `o.ReleaseRef` i użycie go z `WriteBaseline` to `ArgumentException`. `null` znaczy „bez porównania”, więc nieustawiona zmienna daje lokalnie dzisiejsze zachowanie, czyli Error.
- 2026-12-23, raport paczki nie jest kodowany pod logi CI. Test i tak wykonuje kod analizowanego projektu, więc nie ma tu granicy zaufania, którą ma CLI.
- 2026-12-23, dokładna wersja `Core`: NuGet nie ma na to ustawienia dla odwołania do projektu, więc cel w `MigrationGuard.Testing.csproj` zmienia wersję tuż przed zapisem paczki. Nazwa `_GetProjectReferenceVersions` jest wewnętrzna dla NuGet; gdyby znikła, test czytający zbudowaną paczkę zrobi się czerwony.
- 2026-12-23, przykład z `o.ReleaseRef` jest też na stronie MC0001, choć plan wymieniał tylko SPEC: tam użytkownik trafia ze znaleziska.

## Próba na zainstalowanej paczce

- 2026-12-23: paczki spakowane do lokalnego katalogu, a obok zwykłe repozytorium z aplikacją (EF Core 8, Npgsql) i projektem xUnit, który ma tylko `PackageReference`. Refami wydań były branche.

| Przypadek | Wynik |
|---|---|
| Wydanie przestało mapować kolumnę, `dotnet test` z katalogu projektu | zielony, a `o.Report` pokazuje sekcję wydania |
| Wydanie mapuje kolumnę, `dotnet test <ścieżka>.dll` uruchomione spoza repozytorium | `MC0001 error`, „still maps it” |
| Nazwa kolumny została w komentarzu wydania | wyjątek z Warning, miejscem i wskazówką, jak go przepuścić |
| Zestaw skopiowany poza repozytorium | „not a git repository” z katalogiem |
| Płytki klon, jaki robi `actions/checkout` domyślnie | „could not be resolved to a commit” z radą `fetch-depth: 0` albo `git fetch` |
| Płytki klon i samo wydanie pobrane z `--depth 1` | działa; pełna historia nie jest potrzebna, co mówi teraz strona MC0001 |
| Zmienna w CI pusta | „o.ReleaseRef requires a non-empty git ref” |

## Przeglądy i weryfikacja

- 2026-12-23: testy nowego zachowania padały na asercjach (14 na EF Core 8, 14 na EF Core 11, 1 dla zależności paczki), potem zielone. Pierwsza wersja testu paczki zawiesiła się: węzeł MSBuild zostawiony dla następnego buildu trzymał otwarte wyjście. Test wyłącza ponowne użycie węzłów i ma limit dwóch minut.
- 2026-12-23: przegląd kodu dał trzy drobne uwagi. Dwie poprawione, a trzecia dotyczy README, które według planu zmienia r7: zdanie „Only **Error** fails the build” nie jest prawdą przy `o.ReleaseRef`, a ostrzeżenia udanego testu pokazuje też `o.Report`.
- 2026-12-23: przegląd bezpieczeństwa bez uwag.
- 2026-12-23: 2386 testów w 9 przebiegach, 0 pominiętych; build bez ostrzeżeń.

## Zgodność wstecz

- `BREAKING` (źródło: plan, decyzja 2): `MigrationGuard.Testing` wymaga dokładnie swojej wersji `MigrationGuard.Core`. Projekt, który sam przypina nowszą wersję `Core`, dostaje ostrzeżenie NU1608 (sprawdzone na zainstalowanych paczkach), a przy traktowaniu ostrzeżeń jak błędów przestaje się budować; ma podnieść obie razem.
- `SAFE`: `o.ReleaseRef` i `o.Report` są nowe. Bez nich `Assert` i `Analyze` dają to samo co wcześniej.
- `SAFE`: komunikat o błędzie gita w CLI ma na końcu katalog.
