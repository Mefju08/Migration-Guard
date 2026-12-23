# Run log: r5 (MC0019, rada MC0001, pomiar dwóch wersji aplikacji)

- 2026-12-23: branch `feat/release-context-r5` od `feat/release-context-r4` (`441eecb`), bo PR wcześniejszych etapów czekają na tag. **PR scalać po PR etapu r4, a całość po tagu `v0.8.0`.** Do tego czasu widać w nim też commity r3 i r4.

## Pomiar

Laboratorium ma nową komendę `deployments <silnik> <wersja>`. Uruchamia prawdziwe konteksty EF Core starej i nowej wersji aplikacji na jednej tabeli: migracja, zapis nową wersją, odczyt starą, zapis starą, odczyt nową. Dane są w `docs/evidence/data/deployments/`, a strona `docs/evidence/rolling-deployment.md` powstaje z nich. Zmierzone: PostgreSQL 15–19, MySQL 8.4 i 9.7, SQL Server 2017–2025, każdy z EF Core 8 i 11, razem 24 zestawy serwera i dostawcy. Wersje jednego silnika nie różnią się między sobą.

| Kolumna wymagana w wydaniu N | Wynik |
|---|---|
| bez zmian | nowa wersja nie zapisze wiersza (23502, 1364, 515) |
| bez zmian, MySQL bez trybu ścisłego | działa, serwer wpisuje pustą wartość |
| dopuszcza `NULL` | stara wersja rzuca wyjątek przy odczycie |
| z wartością domyślną, także z wcześniejszego `AddColumn` | działa |
| wartość domyślna, a po niej `AlterColumn`, które jej nie powtarza | PostgreSQL działa; MySQL i SQL Server ją gubią, więc zapis pada |
| indeks unikalny zostaje | drugi wiersz nowej wersji pada |
| klucz obcy zostaje, wartości nie ma u rodzica | zapis pada |
| klucz obcy usunięty, a wartości nie ma u rodzica | zapis działa, ale stara wersja z `Include` nie widzi nowych wierszy |
| klucz obcy zostaje, wartość to id istniejącego rodzica | działa |
| rada MC0001 jako dwa wydania | wszystko działa na każdym etapie |

Ponowny pomiar na trzech serwerach (MySQL 8.4, PostgreSQL 18, SQL Server 2022, oba EF Core) dał to samo, co jest w repozytorium.

## Decyzje, których plan nie rozstrzygał

- 2026-12-23, poziom MC0019: Error na PostgreSQL i SQL Server, a na MySQL Warning, gdy zapis pada. Bez trybu ścisłego MySQL przyjmuje wiersz, a według ADR-006 Error musi być prawdą dla każdego. Kolumna dopuszczająca `NULL` to Error na trzech silnikach, bo tam zawodzi klient. Nieznany silnik: Warning, bo niczego na nim nie zmierzono.
- 2026-12-23, ADR-006 dostał skutek „psuje wersję, która jest właśnie wdrażana”. Dotąd mówił tylko o wersji działającej, a MC0019 psuje nową.
- 2026-12-23, MC0019 porównuje modele z migawką modelu, a nie tylko z modelem następnej migracji. Po scaleniu dwóch gałęzi model późniejszej migracji nie zna kolumn z drugiej gałęzi i sam dawałby fałszywe Error.
- 2026-12-23, wątpliwość (surowy SQL wspominający kolumnę, nieznana operacja, brak modelu) daje notę, a nie Warning. Fałszywy Error zatrzymałby build z powodu, którego użytkownik nie widzi w migracji, a nota mówi, co sprawdzić.
- 2026-12-23, `enum` na MySQL nie daje znaleziska: serwer wpisuje pierwszą wartość także w trybie ścisłym (zmierzone).
- 2026-12-23, wartość `defaultValue: ""` dla tekstu bez limitu odrzuca MySQL z dostawcą Oracle'a (błąd 1101). Strona MC0019 podaje działający zapis `defaultValueSql: "('')"`.
- 2026-12-23, strona MC0001 mówiła, że `DropIndex` i `DropForeignKey` mają zostać, i że tego nie sprawdzono. Pomiar potwierdził indeks, a przy kluczu obcym lepsze jest id istniejącego rodzica, bo po usunięciu klucza i z wartością spoza tabeli rodzica stara wersja nie widzi nowych wierszy.
- 2026-12-23, reguła działa w CLI i w `MigrationCheck`, także bez `--release-ref`. `MigrationAnalyzer` wywołany ręcznie dostaje tylko operacje i jej nie zgłasza. Napisane na stronie reguły i w SPEC.
- 2026-12-23, README ma tylko nową radę w dwóch przykładach wyjścia, bo pilnuje ich test. Listę reguł i liczbę 18 poprawi r7.

## Kiedy MC0019 milczy

Każdy wiersz ma test w `LeftBehindFinderTests` albo na skompilowanych migracjach czterech wersji EF Core.

| Przykład | Dlaczego |
|---|---|
| Gałąź A dodaje kolumnę `Phone`, gałąź B migrację bez niej, potem scalenie | migawka ma `Phone` |
| `AddColumn` dodał wymaganą kolumnę z `defaultValue: ""`, rok później właściwość znika | wartość domyślna została w bazie. Gdy późniejsze `AlterColumn` ją usunęło (na MySQL i SQL Server wystarczy, że jej nie powtarza), reguła zgłasza |
| Właściwość była opcjonalna | zapis bez niej przechodzi |
| `DropColumn` jest w tej samej albo późniejszej migracji | kolumna nie zostaje, usunięcie zgłasza MC0001 |
| Znikła cała encja, tabela została | nikt nie dodaje wierszy |
| Kolumna identity, wyliczana albo `rowversion` | wartość nadaje baza |
| Migracja jest w baseline albo w wydaniu z `--release-ref` | jest już wdrożona |

Ograniczenie: po scaleniu gałęzi reguła może przeoczyć kolumnę, której nie zna model migracji z drugiej gałęzi.

## Werdykty korpusu, które przestaną pasować (dla r6)

Treść rady jest częścią kształtu znaleziska, więc nowa rada zmienia skrót. W `corpus/verdicts/MC0001.json` dotyczy to czterech wpisów (`mysql`, `postgresql`, `sqlserver` w edycjach `enterprise` i `standard`):

- było `DropColumnOperation; column=existing; message=32841adc; table=existing`
- będzie `DropColumnOperation; column=existing; message=6042a661; table=existing`

Cztery wpisy `DropTableOperation; message=f58c75dd; table=existing` pasują dalej. Stary skrót policzony tym samym sposobem zgadza się z plikiem, nowy jest obliczony, a nie odczytany z przebiegu korpusu. MC0019 nie ma jeszcze żadnych werdyktów ani kształtu w `OperationShape`.

## Zgodność wstecz

- `BREAKING` (źródło: plan, etap r5): nowa reguła może zatrzymać build, który przechodził. Wyłącza ją `"MC0019": "none"`, a pojedynczą migrację `[SafeToRun("MC0019", "powód")]`.
- `RISKY`: `ProviderProfile.IsIdentityColumn` przyjmuje `ColumnOperation` zamiast `AddColumnOperation`. Wywołania działają bez zmian po przebudowie, a własny profil, który nadpisuje metodę, musi zmienić typ parametru.
- `RISKY`: znalezisko MC0001 o kolumnie ma inną radę. Zmieni się tekst, a identyfikator, poziom i kod wyjścia nie.
- `SAFE`: `ProviderProfile` ma nowe właściwości wirtualne z wartościami domyślnymi.
- `SAFE`: gdy zestaw nie ma migawki modelu albo obok nie ma EF Core, raport ma dodatkową notę, a kod wyjścia się nie zmienia.

## Przeglądy i weryfikacja

- 2026-12-23: testy nowego zachowania padały na asercjach (37), potem zielone.
- 2026-12-23: przegląd kodu dał cztery uwagi. Poprawione, najpierw z testem: jedna kolumna mogła być zgłoszona dwa razy, gdy ręczna operacja nie podała schematu, a dwie migracje o tym samym identyfikatorze kończyły analizę błędem. Uzupełniona lista reguł w SPEC. Czwarta uwaga się nie potwierdziła: gdy zestaw ma typ, którego nie da się załadować, CLI kończy się kodem 2 już przy szukaniu migracji (wniosek z kodu `MigrationLoader`, bez próby).
- 2026-12-23: osobnego przeglądu bezpieczeństwa nie było. Etap nie dodaje danych z zewnątrz, zapytań ani komend; czyta te same skompilowane migracje, a nazwy z nich przechodzą przez istniejące kodowanie raportów.
- 2026-12-23: wyjście CLI na 75 parach przebiegów ma te same kody wyjścia. Różni się radą MC0001 i notą o braku migawki w zestawie, który jej nie ma.
- 2026-12-23: 500 migracji: 0,8–0,9 s, przed etapami r3–r5 0,4–0,7 s.
- 2026-12-23: porządki: sprawdzenie, czy reguła jest wyłączona, ma jedno miejsce zamiast dwóch, a scenariusze laboratorium są krótsze. Nie zmieniono: wspólna pamięć modeli dla porównania z wydaniem i dla MC0019 dałaby ok. 60 ms (szacunek), a połączenie `DatabaseObject.Before` i `After` w jedno nie upraszcza kodu, bo tylko jedno z nich zna niepewne nazwy.
- 2026-12-23: twierdzenia tego dziennika sprawdzone osobno na danych pomiaru, trzy zdania doprecyzowane.
- 2026-12-23: 2584 testów w 9 przebiegach, 0 pominiętych; build bez ostrzeżeń. Po porządkach w laboratorium ponowny pomiar na trzech serwerach znów dał te same dane.
