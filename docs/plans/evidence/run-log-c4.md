# Run log — c4 (reguły i poziomy według korpusu)

Próg z ADR-006 jest miernikiem, a nie celem. Najpierw poprawiana jest reguła albo komunikat, według mechanizmu bazy potwierdzonego pomiarem albo dokumentacją. Poziom spada dopiero tam, gdzie reguły nie da się poprawić bez zgadywania. Kształtów nie rozdzielano ani nie zmieniano progów.

- 2026-12-23: branch `feat/evidence-c4` od `feat/evidence-c3` (d90d958), bo PR nr 27 nie był jeszcze scalony. MC0001, MC0002, ADR-004 i ADR-007 należą do równoległego etapu r3 i zostają bez zmian.

## Reguły

- 2026-12-23: **MC0004, powtórzone `NOT NULL`.** Pomiar: na MySQL 8.4 to zmiana metadanych, na SQL Server i na PostgreSQL bez wartości domyślnej praca nie zależy od wielkości tabeli. Reguła milczy, gdy wcześniejsza migracja albo wcześniejsza operacja już ustawiła `NOT NULL`. Wyjątek z pomiaru: PostgreSQL przed wersją 17 i operacja z wartością domyślną, bo Npgsql dopisuje wtedy `UPDATE … WHERE … IS NULL`, który czyta całą tabelę pod `ACCESS EXCLUSIVE`; PostgreSQL 17 pomija ten odczyt.
- 2026-12-23: **historia kolumny** pochodzi z operacji wcześniejszych migracji, a nie z `OldColumn`, bo `OldColumn` po scaleniu gałęzi bywa nieaktualne. Surowy SQL, który może zmienić schemat, oraz migracja pominięta przez baseline czynią historię nieznaną i reguła znowu zgłasza. To kierunek bezpieczny: nieznane nie wycisza.
- 2026-12-23: **MC0004 na MySQL razem ze zmianą typu.** Jest jedna instrukcja `MODIFY COLUMN`, a nowy typ przyjmuje tylko `ALGORITHM=COPY`, więc zapisy czekają (pomiar na 8.4). Komunikat mówi to wprost, a gdy zmiana typu jest tylko możliwa, podaje warunek.
- 2026-12-23: **MC0005, typ bez nazwy.** Typ sprzed zmiany bierze się z historii kolumny. Nowy typ, którego operacja nie nazywa, bierze się z modelu w pliku `.Designer.cs` tej migracji, a dopiero potem z typu domyślnego dostawcy. EF Core robi to samo (`MigrationsSqlGenerator.GetColumnType` w wersjach 8.0.11 i 9.0.0): szuka kolumny w modelu po nazwie, niezależnie od późniejszych operacji, i bierze jej typ tylko przy zgodnej długości, precyzji, skali i pozostałych cechach. Model czyta ten sam mechanizm co analiza wydania (EF Core projektu, nie narzędzia) i dopiero wtedy, gdy reguła o niego pyta. Gdy modelu nie da się odczytać, typ zostaje nieznany, a analiza trwa dalej.
- 2026-12-23: **poprawka po pierwszym przebiegu.** Trzy zgłoszenia MC0005 na SQL Server były nadal fałszywe. Dwie przyczyny. Pierwsza: reguła brała typ z modelu tylko dla ostatniej operacji na kolumnie, czego EF Core nie robi. Druga: słowo `INTO` w surowym SQL czyniło historię nieznaną, więc robiło to każde `INSERT INTO`; `SELECT INTO` tworzy tylko tabelę, której jeszcze nie ma, więc nie zmienia znanej kolumny. Test `TypeChange_ModelDescribesALaterStateOfTheColumn…` z tego etapu utrwalał pierwszą pomyłkę i został zastąpiony.
- 2026-12-23: **druga poprawka.** Po niej historia była znana także tam, gdzie kolumnę utworzyła migracja EF Core 2, której model nie nazywa typu, i drugi przebieg pokazał trzy nowe fałszywe zgłoszenia. Gdy historia i typ domyślny dostawcy milczą, liczy się teraz `oldType` z samej migracji.
- 2026-12-23: **MC0006, tabela z tej samej migracji.** Reguła milczy. Klucz obcy nowej tabeli blokuje istniejącą tabelę nadrzędną, ale praca nie zależy od wielkości żadnej tabeli, a lżejszej drogi nie ma: `NOT VALID` bierze tę samą blokadę (pomiar na wszystkich serwerach). Zgłoszenie nie miałoby więc rady. Zostaje czekanie na blokadę i o nim mówi MC0008, gdy tabela nadrzędna jest zadeklarowana jako duża. Wyjątek, gdy klucz wskazuje istniejącą tabelę: surowy SQL przed kluczem, który wymienia nową tabelę (także pod nazwą sprzed `RenameTable`), mógł ją wypełnić, a wtedy klucz sprawdza te wiersze. To Warning, bo SQL nie jest parsowany. Nowy przypadek w macierzy: `mc0006-new-child-filled`.
- 2026-12-23: **lista rozbieżności jest pusta.** Wpis `mc0006-inline` usunięty z powodu z poprzedniego punktu. Przypadki `mc0006-inline` i `mc0006-new-child` mają cechę „nie ma lżejszej drogi”, więc sama krótka blokada nie jest dla nich pominiętym ryzykiem, a praca rosnąca z tabelą nadal by nim była.
- 2026-12-23: **MC0007, kolejność.** Komunikat o blokadzie schematu pojawia się tylko wtedy, gdy zmiana schematu istniejącej tabeli poprzedza zmianę danych w tej samej transakcji. Późniejsza zmiana schematu bierze swoją blokadę, gdy dane są już zmienione. Wiersze nowej tabeli nie należą do nikogo, więc ich zmiana nie jest zgłaszana, chyba że trwa blokada z wcześniejszej operacji.
- 2026-12-23: **MC0007 na MySQL.** MySQL zatwierdza każdą zmianę schematu osobno (dokumentacja, „Statements That Cause an Implicit Commit”), więc zmiana danych nie trzyma cudzej blokady schematu. Prawdziwe ryzyko jest inne: gdy późniejszy krok padnie, wcześniejsze zostają, a EF Core nie zapisuje migracji jako wykonanej, więc następne wdrożenie uruchomi je od nowa. Komunikat mówi o tym i o blokadach wierszy.
- 2026-12-23: **MC0008** liczy tylko istniejące duże tabele oraz istniejące duże tabele nadrzędne kluczy obcych, także z `CreateTable`. Na tabelę, którą tworzy migracja, nikt nie czeka.
- 2026-12-23: **MC0009, dwa poziomy.** Warning zostaje tam, gdzie operacje dowodzą utraty danych. Info ma wszystko, co zależy od surowego SQL, bo nazwy w tekście nie mówią, czy `Down` dane usuwa, czy przywraca. Komunikat Info mówi, że narzędzie nie wie. Uzupełnienie wartością domyślną nowej kolumny albo `NULL` nie jest uzupełnieniem. `UPDATE` w treści procedury, funkcji albo wyzwalacza na SQL Server nie wykonuje się w migracji: treść sięga do końca partii (`GO`), więc wystarcza sprawdzenie początku partii.
- 2026-12-23: **MC0010, podpowiedź według silnika.** PostgreSQL: brak `CONCURRENTLY`. SQL Server: brak `ONLINE = ON`, a przy edycji `standard`, która go nie ma, że indeks blokuje zapisy. MySQL i nieznany dostawca: bez podpowiedzi.
- 2026-12-23: **MC0011** bierze typ z operacji, z modelu albo z typu domyślnego dostawcy. Typ nadal nieznany zostaje nieznany i reguła zgłasza „may rewrite”.
- 2026-12-23: **MC0012 na MySQL.** Wiersz, który łamie warunek, kończy instrukcję błędem 3819 (pomiar). Komunikat to mówi.
- 2026-12-23: **MC0018 na PostgreSQL.** Komunikat obiecywał krótką blokadę. Teraz mówi, że blokada trwa do końca transakcji, a krótkie jest samo usunięcie.
- 2026-12-23: **MC0003, indeks online po operacji, która blokuje tabelę: Warning.** Pomiar potwierdza blokadę na czas budowy, ale surowy SQL albo zmiana danych tylko mogą ją zostawić, a korpus nie ma ani jednego indeksu online na SQL Server.

## Przegląd kodu

- 2026-12-23: `code-review` na poziomie `high`: 7 uwag. Naprawione z testem: MC0009 milczała, gdy w jednym tekście T-SQL po `DROP INDEX` było bez średnika `DROP TABLE`; MC0006 nie widziała nowej tabeli wypełnionej przed `RenameTable`; brakowało testu modelu, który nie nazywa typów. Zostaje na później: `Down` z surowym `ALTER TABLE … DROP COLUMN` nie liczy się w MC0009 jako usunięcie danych. Było tak przed tym etapem, a zmiana dodałaby nowy rodzaj zgłoszeń.

## Pomiary

- 2026-12-23: nowe przypadki (powtórzone `NOT NULL`, `NOT NULL` ze zmianą typu, warunek łamany przez wiersze, wypełniona nowa tabela) wymagały ponownego pomiaru wszystkich serwerów. Pierwsza próba uruchomiła kilka serwerów naraz i zabrakło pamięci. Wyniki przerwanych pomiarów nie weszły do repo, a reszta idzie po jednym serwerze.
- 2026-12-23: **`mc0006-new-child-filled` jest tylko na PostgreSQL i MySQL.** Laboratorium SQL Server liczy odczytane strony i blokady tabeli `orders`, więc nie przypisze sprawdzania wierszy nowej tabeli. Na tym silniku ryzyko opiera się na zmierzonym `mc0006-add-foreign-key`: `Sch-M` na obu tabelach i odczyt każdego wiersza.
- 2026-12-23: **pomiar pracy na MySQL.** Na 9.7 ten przypadek przerwał pomiar („0 and 0 bytes written”). Przyczyna, sprawdzona na serwerze 9.7: licznik `Innodb_data_written` rośnie dopiero przy zapisie na dysk, a zmienione wiersze trafiają tam po instrukcji. `INSERT` 1000 wierszy dawał od razu 0 bajtów, a 40 000 wierszy od 0 do 2,1 MB. Laboratorium dodaje teraz przyrost dziennika redo (`Innodb_redo_log_current_lsn`), który rośnie w chwili zmiany: 30–62 KB wobec 2,6–2,7 MB. Oba serwery MySQL zmierzono od nowa. Wyniki MySQL 8.4 są identyczne jak przy poprzednim sposobie. Nowe przypadki są zmierzone na wszystkich 15 serwerach.

## Test odczytu symboli

- 2026-12-23: jednorazowa porażka `UnusableSymbols_ChangeOnlyTheLocations`: **przyczyna potwierdzona i naprawiona.** Porażka wróciła przy zwykłym przebiegu testów (parametr „from another build”) i zostawiła treść: asercje przeszły, a `Directory.Delete` w `Dispose` rzucił `IOException`, bo `MigrationGuard.Fixtures.deps.json` trzymał inny proces. `Dispose` łapał tylko `UnauthorizedAccessException`.
- Ten plik czyta natywny host .NET (`AssemblyDependencyResolver`). Eksperyment poza repo: 1500 prób bez procesów potomnych dało 0 blokad, a 250 prób przy równoległym uruchamianiu procesów dało 7 blokad z tym samym komunikatem, i po zakończeniu procesów każdy katalog dał się usunąć. Wniosek: uchwyt dziedziczy proces, który inny test uruchamia w tej samej chwili. Współdzielonego pliku ani stanu statycznego w teście nie ma.
- Wada dotyczyła tylko sprzątania w testach, nie narzędzia. Obie klasy, które uruchamiają narzędzie we własnym procesie na kopii zestawu, sprzątają teraz przez `ToolDirectory.Delete`.

## Korpus

- 2026-12-23: trzy przebiegi `corpus.yml` w GitHub Actions, każdy 15 zadań zielonych, z dotychczasową izolacją: [51292646389](https://github.com/Mefju08/Migration-Guard/actions/runs/51292646389) na 8af5838, [51299019102](https://github.com/Mefju08/Migration-Guard/actions/runs/51299019102) na ffbc7c5 i [51301172629](https://github.com/Mefju08/Migration-Guard/actions/runs/51301172629) na 55e0856. Raport powstał z ostatniego. Różni się on od pierwszego tylko brakiem trzech fałszywych zgłoszeń MC0005 na SQL Server.
- 2026-12-23: **nowe odczyty.** 58 z 317 kształtów przeczytali od nowa dwaj niezależni agenci, bez wglądu w plan, dziennik, dawne werdykty i odpowiedzi drugiego: 38 ma nowy tekst, a 20 ten sam tekst, ale inny zbiór zgłoszeń (MC0004 3, MC0005 2, MC0007 16, MC0008 14, MC0009 17, MC0010 4, MC0012 1, MC0018 1). Zgodni w 56: 47 razy True, 8 razy False, raz Uncertain. Różnica w dwóch, oba MC0009 na poziomie Info.
- 2026-12-23: **przeniesione odczyty: 259.** Warunek był ostrzejszy niż w zleceniu: ten sam tekst komunikatu i rady (skrót `message` w kształcie) oraz dokładnie ten sam zbiór zgłoszeń. Żaden odczyt nie został przeniesiony mimo zmiany tekstu. Według reguł: MC0001 6, MC0002 7, MC0003 7, MC0004 12, MC0005 60, MC0006 12, MC0007 13, MC0008 52, MC0009 55, MC0010 4, MC0011 20, MC0012 2, MC0014 2, MC0017 7.
- 2026-12-23: **powód werdyktu MC0004 na PostgreSQL** pochodzi od czytelnika B. Obaj dali True, ale tylko B zauważył, że około 20 zgłoszeń powtarza wcześniejszą zmianę. Są prawdziwe, bo niosą wartość domyślną, a na PostgreSQL 15 i 16 `UPDATE` dostawcy i tak czyta całą tabelę (pomiar `mc0004-repeated-with-default`).
- 2026-12-23: MC0009 na poziomie Info ma 75% niepotwierdzonych na PostgreSQL (8 zgłoszeń) i 100% na SQL Server (4). To zgłoszenia, przy których komunikat mówi, że narzędzie nie wie, czy dane giną. Czytelnicy sprawdzili `Down` i w większości dane wracają. Bez parsowania SQL nie da się tego rozstrzygnąć, a dla Info ADR-006 nie ma progu.

## Poziomy

- 2026-12-23: **podniesione do Error:** MC0003, MC0004 i MC0006 na SQL Server, MC0006 na PostgreSQL i MySQL, MC0011 na SQL Server Standard. Każda para ma co najmniej 20 niezależnych zgłoszeń z co najmniej 3 projektów i 0 niepotwierdzonych. Liczby są w ADR-006.
- 2026-12-23: **bez podniesienia:** MC0011 na PostgreSQL (1 zgłoszenie) i na SQL Server Enterprise (15 niezależnych), MC0004 na MySQL (9 niezależnych) oraz indeks online na SQL Server w transakcji z wcześniejszą operacją (żadnego przypadku w korpusie).
- 2026-12-23: **test poziomów** `SeveritiesAgainstCorpusTests` porównuje poziomy reguł z raportem korpusu. Ręczne podniesienie dowolnej pary, której raport nie popiera, daje czerwony test. Poziomy Error, które opierają się na samym laboratorium, bo próbka jest mała, są w teście wymienione z nazwy, a wpis przestaje być dozwolony, gdy próbka urośnie.
- 2026-12-23: **klucze obce nowych tabel (`mc0006-inline`)** w korpusie: 131 w 14,8% migracji na MySQL, 189 w 14,1% na PostgreSQL i 77 w 6,3% na SQL Server.

## Pominięte migracje jako historia (uwaga orkiestratora do PR 31)

- 2026-12-23: **problem.** `ToolRunner` i `MigrationCheck` podawały silnikowi migracje z baseline i z `--baseline-ref` bez operacji, a pusta migracja czyści `ColumnHistory`. W zalecanym przebiegu CI powtórzone `NOT NULL` wracało więc jako MC0004, choć pełny przebieg go nie zgłaszał. Korpus tego nie pokazał, bo analizuje całą historię bez baseline.
- 2026-12-23: **decyzja.** Pominięta migracja jest czytana (tylko `Up`), ale nie oceniana. Robi to nowa publiczna metoda `MigrationLoader.ReadSkipped`, wspólna dla CLI i paczki testowej; jest publiczna, bo paczka testowa nie ma dostępu do wnętrza Core. Każdy wyjątek daje migrację bez operacji, czyli nieznaną historię. Kod wyjścia, liczby, pokrycie i noty się nie zmieniają (ADR-002).
- 2026-12-23: **kolejność.** W historii najpierw są wszystkie pominięte migracje, także z późniejszym znacznikiem czasu, bo baza już je ma.
- 2026-12-23: **operacja własnego typu** czyści całą historię, bo tylko generator SQL projektu wie, co wykonuje. Dotyczy to też klas dziedziczących po operacjach EF Core i operacji z paczek dostawców.
- 2026-12-23: **zapis nazw.** Zmiana tabeli zapisanej raz ze schematem, a raz bez, albo inną wielkością liter, unieważnia wcześniejszy wpis. Cena to dodatkowe zgłoszenie na bazie, która te nazwy rozróżnia; odwrotny wybór dawałby ciszę.
- 2026-12-23: **niezmiennik.** Migracja oceniana z poprzednimi w baseline daje te same znaleziska co pełny przebieg: 16 par kontekst i baza w testach CLI i 5 w testach paczki, dla każdej liczby pominiętych. Z plikiem baseline nie ma żadnego wyjątku. Z `--baseline-ref` na EF Core 9 wdrażane migracje mają wspólną transakcję i różnić się mogą tylko trzy reguły: MC0003 (indeks online czeka za blokadą z wcześniejszej migracji), MC0007 (zmiana danych trwa, gdy wcześniejsza migracja trzyma blokady schematu) i MC0010 (surowy SQL z `ONLINE = ON` po takiej blokadzie nie jest już zalecaną postacią). Test sprawdza, że różnią się dokładnie te trzy.
- 2026-12-23: **czas.** 1000 wygenerowanych migracji po 8 operacji, 999 w baseline, mediana z czterech przebiegów CLI: 0,26 s przed poprawką i 0,88 s po. Pełny przebieg wszystkich 1000 trwał 1,39 s.
- 2026-12-23: **przegląd kodu** znalazł dwie wady naprawione z testami: pominięta migracja z dwiema kolumnami o tej samej nazwie kończyła przebieg kodem 2, a zmiana zapisana inną wielkością liter nie docierała do historii. Zostawione: `Up` pominiętej migracji może pisać na standardowe wyjście (tak samo jak ocenianej), a oceniana migracja, której nie da się odczytać, nie zostawia luki w historii (przebieg i tak kończy się kodem 2).

## Przed i po

Udział zgłoszeń niepotwierdzonych (False i Uncertain), w nawiasie liczba zgłoszeń; „mała” oznacza próbkę poniżej progu ADR-006.

| Reguła | Silnik | Przed c4 | Po c4 |
|---|---|---|---|
| MC0003 | SQL Server | Warning 0.0% (219) | Error 0.0% (219) |
| MC0004 | MySQL | Warning 100.0% (51, mała) | Warning 0.0% (33, mała) |
| MC0004 | PostgreSQL | Error 100.0% (68, mała) | Error 0.0% (67, mała) |
| MC0004 | SQL Server | Warning 0.0% (74) | Error 0.0% (74) |
| MC0005 | SQL Server | Error 4.5% (22, mała); Warning 92.9% (14, mała) | Error 0.0% (22, mała) |
| MC0006 | MySQL | Warning 0.0% (62) | Error 0.0% (62) |
| MC0006 | PostgreSQL | Warning 0.0% (155) | Error 0.0% (155) |
| MC0006 | SQL Server | Warning 0.0% (105) | Error 0.0% (105) |
| MC0007 | MySQL | Warning 36.2% (69) | Warning 0.0% (69) |
| MC0007 | PostgreSQL | Warning 9.5% (116) | Warning 0.0% (116) |
| MC0007 | SQL Server | Warning 6.8% (103) | Warning 0.0% (93) |
| MC0008 | MySQL | Info 3.5% (372) | Info 0.6% (361) |
| MC0008 | PostgreSQL | Info 18.4% (592) | Info 12.4% (542) |
| MC0008 | SQL Server | Info 18.1% (581) | Info 1.4% (483) |
| MC0009 | MySQL | Warning 31.3% (16, mała) | Warning 0.0% (11, mała) |
| MC0009 | PostgreSQL | Warning 51.2% (41) | Warning 4.5% (22); Info 75.0% (8, mała) |
| MC0009 | SQL Server | Warning 38.1% (42) | Warning 3.7% (27); Info 100.0% (4, mała) |
| MC0010 | SQL Server | Info 0.5% (199) | Info 0.0% (199) |
| MC0011 | SQL Server Enterprise | Warning 81.0% (100) | Warning 0.0% (19, mała) |
| MC0011 | SQL Server Standard | Warning 0.0% (174) | Error 0.0% (174) |
| MC0012 | MySQL | Error 100.0% (2, mała) | Error 0.0% (2, mała) |
| MC0018 | PostgreSQL | Warning 100.0% (120) | Warning 0.0% (120) |

Bez zmian: MC0001 MySQL, MC0001 PostgreSQL, MC0001 SQL Server, MC0002 MySQL, MC0002 PostgreSQL, MC0002 SQL Server, MC0003 PostgreSQL, MC0005 MySQL, MC0005 PostgreSQL, MC0010 MySQL, MC0010 PostgreSQL, MC0011 PostgreSQL, MC0012 PostgreSQL, MC0012 SQL Server, MC0014 PostgreSQL, MC0014 SQL Server, MC0017 MySQL, MC0017 PostgreSQL, MC0017 SQL Server.
