# Run log — c3 (przebieg, werdykty i raport)

- 2026-12-22: branch `feat/evidence-c3` od `feat/release-0-7-0` (e7) z włączonym `feat/evidence-c3a`. Etapy r1 i r2 innego planu nie wchodzą, bo trafią na `master` dopiero po wydaniu 0.7.0. Poziomy, reguły i progi zostają bez zmian; decyduje o nich c4.
- 2026-12-22: **SQL Server ma cztery przebiegi**: `enterprise` i `standard`, każdy przy małych i przy dużych tabelach. Przebiegu bez edycji nie ma, bo plan (decyzja 3) liczy odsetek osobno dla każdej edycji. Udział rozpoznanego surowego SQL podajemy dla Enterprise, bo tylko tam narzędzie rozpoznaje własną radę z `ONLINE = ON`; raport to mówi.
- 2026-12-22: **kształt MC0003 dla indeksu online ma cechę `before`**: rodzaj pierwszej wcześniejszej operacji tej samej transakcji, która może zablokować istniejącą tabelę, albo `nothing`. Gdy wcześniej jest surowy SQL, cecha jest skrótem jego treści. Cechę liczy runner, a nie reguła, z tego samego powodu co w c3a: błąd reguły nie może się ukryć w kształcie. Tabela utworzona wcześniej w tej samej migracji się nie liczy, także gdy osobna transakcja już ją zatwierdziła.
- 2026-12-22: **próbkę losuje polecenie `sample`** z rozmiarem i ziarnem, a kolejność wyznacza skrót SHA-256 z ziarna i kształtu. `Random` z ziarnem może dać inne liczby w innej wersji .NET, a próbkę musi dać się odtworzyć.
- 2026-12-22: **pierwszy przebieg** na 27ec964: https://github.com/Mefju08/Migration-Guard/actions/runs/51082443519, 13 projektów, 315 kształtów (389 licząc edycje SQL Server osobno). Dziesięciu agentów przeczytało je w pięciu częściach, po dwóch na część, z tą samą instrukcją i bez wglądu w plan, dziennik i cudze odpowiedzi. Zgodność: 305 z 315.
- 2026-12-22: **rozdzielone kształty niejednorodne.** W 11 kształtach obaj oceniający napisali, że jeden kształt obejmuje znaleziska prawdziwe i fałszywe. Plan (decyzja 3) wymaga, żeby cechy kształtu rozstrzygały o prawdziwości komunikatu, więc brakowało cechy, a nie wiedzy. Doszły: zmiana typu przy MC0004, kolumna przy MC0005 bez nazwanego nowego typu, położenie zmiany schematu względem zmiany danych przy MC0007, klucz obcy do istniejącej tabeli i zmiany danych przy nowej tabeli w MC0008, wartości uzupełnienia w MC0009. Kształty, które się przez to zmieniły, czytają od nowa inni agenci. Pozostałe zachowują pierwsze odczyty.
- 2026-12-22: **10 kształtów z rozbieżnymi odczytami zostaje niepewnych**, bo ponowny odczyt byłby trzecim głosem. Cechy dodano tak, żeby te kształty się nie zmieniły.
- 2026-12-23: **drugi przebieg** na 543682f (https://github.com/Mefju08/Migration-Guard/actions/runs/51090252144 i `51090280893`): 391 kształtów, 285 bez zmian. Liczba znalezisk taka sama jak w pierwszym (6392), a 10 kształtów z rozbieżnymi odczytami bez zmian. Dwie nowe pary agentów przeczytały 103 nowe kształty i 3, z których wydzieliła się część znalezisk.
- 2026-12-23: **błąd w nowej cesze, znaleziony przez jednego z oceniających:** klucz obcy nowej tabeli do niej samej liczył się jak klucz do istniejącej tabeli. Po poprawce (e357bb3) zmieniło się 7 kształtów MC0008. Ich odczyty odpadły, bo dotyczyły innego zbioru znalezisk, i zrobiła je kolejna para agentów.
- 2026-12-23: **przebiegi ostateczne**: `51265156568` i `51265179518` na e357bb3 oraz https://github.com/Mefju08/Migration-Guard/actions/runs/51266697332 na af7de48. Wszystkie 13 plików `result.json` jest identycznych w trzech przebiegach, więc raport też. Późniejsza zmiana dotyczy tylko polecenia `sample`. Tabelę reguł i sumę surowego SQL przeliczył osobny skrypt w Pythonie: 57 wierszy, 0 różnic.
- 2026-12-23: **odczyty razem**: 391 kształtów, 378 zgodnych (285 `True`, 93 `False`), 13 rozbieżnych. Każdy kształt czytało dwóch agentów tego samego modelu, więc mogą się mylić tak samo.
- 2026-12-23: **co zmieniło rozdzielenie kształtów.** Udział zgłoszeń niepotwierdzonych przed i po: MC0007 na PostgreSQL 43,1% → 9,5%, na SQL Server 46,6% → 6,8%, na MySQL bez zmian (36,2%); MC0008 na MySQL 14,2% → 3,5%, na PostgreSQL 27,2% → 18,4%, na SQL Server 22,7% → 18,1%; MC0009 na MySQL 43,8% → 31,3%, na PostgreSQL 53,7% → 51,2%, na SQL Server 42,9% → 38,1%; MC0005 na SQL Server 41,7% → 38,9%. MC0004 na PostgreSQL poszło w drugą stronę: 0% → 100%. MC0007 na PostgreSQL jest tuż pod progiem: 11 z 116, a jedno zgłoszenie więcej daje 10,3%.
- 2026-12-23: **próbka** ma 30 z 391 kształtów i ziarno 20261223. Edycje SQL Server z tym samym werdyktem są jednym wierszem, bo oceniający widzieli je razem, a właściciel sprawdzałby dwa razy to samo.
- 2026-12-23: **stan `master`**: PR nr 20 i nr 25 są już scalone, a tag `v0.7.0` istnieje, więc ten PR nie czeka na żaden inny. Reguły i profile silników na `master` (2529e63) są takie same jak na tym branchu, więc werdykty ich dotyczą. `master` jest włączony do brancha zwykłym merge, razem z r1 i r2, bo zakaz obowiązywał do tagu. Bez tego GitHub zgłaszał konflikt: branch i `master` miały dwóch wspólnych przodków. Sam `git merge` konfliktu nie miał.

## Dla c4

Reguły ponad progiem ADR-006. Tu są tylko wymienione, poziomy i reguły się nie zmieniły.

| Reguła i silnik | Poziom | Niepotwierdzone | Próbka | Skąd |
|---|---|---|---|---|
| MC0004, PostgreSQL | Error | 68 z 68 niepewnych | mała | Odczyty rozbieżne. Druga migracja jednego projektu powtarza 18 kolumn, które poprzednia już ustawiła jako NOT NULL, więc skanu nie ma. Sprawdzone w źródle; pozostałych 50 żaden oceniający nie podważył. |
| MC0004, MySQL | Warning | 51 z 51 (50 niepewnych, 1 fałszywe) | mała | To samo 18 kolumn. Fałszywe: ta sama instrukcja zmienia też typ, więc kopiuje tabelę. |
| MC0005, SQL Server | Error | 1 z 22 fałszywe | mała | Kolumna dodana w tej samej migracji ma już nowy typ. |
| MC0005, SQL Server | Warning | 13 z 14 fałszywych | mała | Migracja nie nazywa typu, a typ się nie zmienia. |
| MC0007, MySQL | Warning | 25 z 69 fałszywych | wystarcza | MySQL zatwierdza każdą zmianę schematu osobno, więc jej blokada nie trwa podczas zmiany danych. |
| MC0009, wszystkie silniki | Warning | MySQL 5 z 16, PostgreSQL 21 z 41, SQL Server 16 z 42 | mała tylko na MySQL | `Down` nie usuwa uzupełnionych danych, przenosi je z powrotem, uzupełnienie wpisało wartość domyślną albo wcale się nie wykonuje, bo `UPDATE` jest w treści procedury składowanej. |
| MC0011, SQL Server Enterprise | Warning | 81 ze 100 fałszywych | wystarcza | Migracja nie nazywa typu, ale wynika on z modelu (np. `bit`, `int`, `uniqueidentifier`, `nvarchar` z długością), a stała wartość domyślna zmienia wtedy tylko metadane. Tekst bez długości nadal przepisuje tabelę. |
| MC0012, MySQL | Error | 2 z 2 niepewnych | mała | Odczyty rozbieżne: w jednej migracji warunek ma nazwy w cudzysłowie, które MySQL czyta jako tekst. |
| MC0018, PostgreSQL | Warning | 120 ze 120 niepewnych | wystarcza | Odczyty rozbieżne: komunikat mówi, że blokada jest krótka, a trwa do końca transakcji. |

Osobno: MC0010 na SQL Server podpowiada `CONCURRENTLY`, którego ten silnik nie ma (1 zgłoszenie). Tekst pasujący do podpowiedzi to indeks na tabeli tymczasowej w procedurze, której migracja nie uruchamia.

Surowy SQL to 62,5% operacji i jest w 24,0% migracji, ale 11 676 z 12 781 takich operacji pochodzi z jednego kontekstu, `StatisticsDbContext`. Bez niego udział wynosi 12,9% operacji.

## Przeglądy

- 2026-12-23: `code-review` (high) zmian w kształtach: 4 uwagi, wszystkie naprawione z testem. `security-review`: bez uwag do poprawy. `simplify`: scalone ustalanie typu kolumny i tabeli nadrzędnej oraz skrót SHA-256; pominięte równoległe starty narzędzia (limit pamięci izolacji) i wolna pętla dla indeksów online, bo korpus nie ma żadnego takiego indeksu.
- 2026-12-23: `claims-checker` sprawdził 21 twierdzeń z tego dziennika: 18 potwierdzonych, 2 uogólnienia zawężone (przyczyny MC0009, typy MC0011), 1 oznaczone jako wniosek i sprawdzone w kodzie reguły (podpowiedź MC0010, `RawSqlRule.cs:28`).
- 2026-12-22: test `UnusableSymbols_ChangeOnlyTheLocations("corrupt")` na net8.0 padł raz w pełnym przebiegu. Potem nie padł w żadnym z 36 powtórzeń ani w kolejnych pełnych przebiegach. Przyczyna nieustalona, a `src/` i ten test są w tym etapie bez zmian.

## Nie sprawdzono

- Żaden człowiek nie obejrzał werdyktów. Próbka czeka na właściciela przed 0.8.0.
- Przy kształtach z więcej niż czterema przykładami oceniający nie musieli otworzyć wszystkich. MC0004 na PostgreSQL pokazuje, że to ma znaczenie: pierwsza para nie zauważyła powtórzonych kolumn.
- Korpus nie ma indeksu online, więc cecha `before` i ten kształt MC0003 nie mają werdyktu.
