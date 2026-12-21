# Dowód: reguły sprawdzone na silnikach i na prawdziwych migracjach

Zadanie: etap „Dowód” rozwoju MigrationGuard, w pięciu punktach: (1) laboratorium blokad w CI, które dla każdej reguły, silnika i wspieranej wersji wykonuje operację na jednorazowej bazie, odczytuje blokady i przepisanie tabeli i publikuje macierz wyników; (2) korpus co najmniej 10 publicznych projektów EF Core z powtarzalnym raportem fałszywych alarmów i odsetkiem migracji z surowym SQL; (3) zasada, kiedy reguła może mieć `Error` i `Warning`, oparta na korpusie; (4) edycja SQL Server i lista obsługiwanych providerów MySQL z testami; (5) zakres transakcji zależny od wersji EF Core. Jeżeli pomiar podważy regułę, plan mówi, jak ją poprawić · Zadanie finansowe: nie

Skrót źródła „pełnomocnictwo” znaczy: pełnomocnictwo właściciela z 2026-12-21 do samodzielnego rozstrzygania decyzji na korzyść jakości; przed 1.0 zgodność wstecz nie jest ograniczeniem. Pełnomocnictwo nie obejmuje akceptacji licencji Microsoftu ani zgody na uruchamianie obcego kodu. Obie zgody udzielono osobno 2026-12-22; ich zakres jest niżej na liście właściciela.

Plan obejmuje dwa wydania: 0.7.0 „pomiar silników” (etapy e1–e7) i 0.8.0 „korpus” (etapy c1–c5). Produkt nadal nie łączy się z bazą, nie wykonuje migracji i nie parsuje SQL. Bazy i obce projekty uruchamia tylko CI tego repozytorium.

## Stan obecny

Kod: `master` `f60cd53`, 2026-12-21. „Zmierzone” znaczy: wykonane 2026-12-21 i 2026-12-22 w jednorazowych kontenerach, poza repozytorium. „Z dokumentacji” i „z odczytu źródeł” znaczy: przeczytane, bez uruchomienia.

**Skąd reguły biorą dziś fakty**
- Zasada faktów dopuszcza tylko oficjalną dokumentację; fakt bez niej dostaje „TODO: verify” i poziom Warning — `docs/SPEC.md` §5, „Rule facts policy”. Żadna reguła nie ma testu na silniku: projekt nie uruchamia bazy w testach ani w CI (`.github/workflows/ci.yml`, `tests/`).
- Poziomy reguł są wpisane w klasach reguł, a trzy różnice między silnikami (MC0003 i MC0004) w profilach — `src/MigrationGuard.Core/Rules/`, `Providers/SqlServerProfile.cs:31,42`, `Providers/MySqlProfile.cs:37`.

**PostgreSQL 15.20, 16.16, 17.12, 18.7 i 19.0 — zmierzone.** Operacje EF przepuszczone przez generator SQL Npgsql EF 8.0.11, tabele po 1000 i 40 000 wierszy. Wyniki są identyczne we wszystkich pięciu wersjach.

| Reguła | Wynik pomiaru | Co z tego wynika |
|---|---|---|
| MC0001, MC0002 | blokada ACCESS EXCLUSIVE, bez skanu i przepisania | poziom Error wynika z łamania poprzedniej wersji aplikacji, nie z blokady |
| MC0003 | SHARE, skan, zapis zablokowany, odczyt działa | potwierdzona |
| MC0004 | ACCESS EXCLUSIVE i pełny skan; po ważnym `CHECK` skanu nie ma | potwierdzona |
| MC0005 | int→bigint, varchar(50)→(40), text→varchar(100), numeric(10,2)→(12,4) przepisują tabelę; varchar(50)→(100), varchar→text i numeric(10,2)→(12,2) nie | potwierdzona dla prawdziwych zmian typu |
| MC0005 | zmiana samego typu CLR (`int` na enum) przy kolumnie `integer`: bez skanu i przepisania | **fałszywy Error** |
| MC0005 | timestamptz→timestamp i odwrotnie: przy strefie sesji UTC bez przepisania, przy `Europe/Warsaw` z przepisaniem | twierdzenie prawdziwe tylko warunkowo |
| MC0006 | SHARE ROW EXCLUSIVE na obu tabelach, skan, zapis zablokowany w obu; z `NOT VALID` bez skanu | potwierdzona |
| MC0011 | `now()` i `CURRENT_TIMESTAMP`: bez przepisania | **fałszywy alarm** |
| MC0011 | `clock_timestamp()`, `gen_random_uuid()`: przepisanie | potwierdzona |
| MC0012 | ACCESS EXCLUSIVE i skan; z `NOT VALID` bez skanu | potwierdzona |
| MC0013, MC0014 | kolumna generowana STORED i identity: przepisanie; kolumna VIRTUAL (od 18) nie | potwierdzone |
| MC0015 | ACCESS EXCLUSIVE i skan | potwierdzona |
| MC0018 | ACCESS EXCLUSIVE, ale bez skanu i przepisania; czas nie rośnie z tabelą | **Error nieuzasadniony** |

- Fałszywy Error MC0005 bierze się z `clrChanged || columnTypeChanged` (`src/MigrationGuard.Core/Rules/AlterColumnTypeRule.cs:40-48`) i z tego, że dla typu spoza `WideningSafeTypes` profil uznaje identyczne typy za przepisanie (`Providers/PostgreSqlProfile.cs:84-103`).
- Fałszywy alarm MC0011 bierze się z `defaultIsConstant`, które jest prawdą tylko dla `DefaultValue` (`Rules/AddNotNullColumnRule.cs:28`). `docs/rules/MC0011.md:19` podaje `now()` jako przykład funkcji volatile. Katalog `pg_proc` mówi, że jest stabilna. Zmierzone.
- Nie przepisują tabeli też: `CURRENT_DATE`, `transaction_timestamp()`, `statement_timestamp()`, `now()` i `CURRENT_TIMESTAMP` z `AT TIME ZONE 'utc'`, `now() + interval '1 day'`, literały liczbowe, logiczne i tekstowe oraz literał z rzutowaniem na `jsonb`, `uuid` i `int[]`. Przepisują: `random()` i `nextval()`, a na 18.7 także `uuidv7()`. Zmierzone na 15–19 (`uuidv7()` tylko na 18.7).
- **Rady MC0004, MC0006 i MC0012 nie działają w pokazanej postaci.** Strony reguł pokazują `NOT VALID` i `VALIDATE CONSTRAINT` jedno pod drugim i nie wspominają o osobnej migracji ani transakcji (`docs/rules/MC0004.md`, `MC0006.md`, `MC0012.md`). W jednej migracji to jedna transakcja, więc silna blokada z `NOT VALID` trzyma przez całą walidację. `VALIDATE` w osobnej transakcji bierze tylko SHARE UPDATE EXCLUSIVE. Zmierzone na 15–19.
- Rada MC0015 działa: `ADD CONSTRAINT … USING INDEX` po zbudowaniu indeksu współbieżnie nie czyta tabeli. Zmierzone na 15–19.
- Klucz obcy zadeklarowany wewnątrz `CREATE TABLE` też blokuje zapis w istniejącej tabeli nadrzędnej (SHARE ROW EXCLUSIVE), a MC0006 widzi tylko osobne `AddForeignKeyOperation`. Zmierzone na 15–19.
- Budowanie i usuwanie indeksu `CONCURRENTLY` da się zaobserwować powtarzalnie: druga transakcja z otwartym zapisem wstrzymuje DDL, a wtedy `pg_locks` pokazuje SHARE UPDATE EXCLUSIVE i próbny zapis przechodzi. Zmierzone na 18.7, ale surowego wyniku tej próby nie zapisano, więc e1 ją powtarza.

**MySQL 8.4.13 i 9.7.4 — zmierzone.** Pomelo 8.0.3, wyniki identyczne.
- Bez blokady zapisu: usunięcie, zmiana nazwy i dodanie kolumny, indeks, ograniczenie UNIQUE, NOT NULL (z przebudową), varchar(50)→(60), kolumna VIRTUAL. Milczenie MC0003, MC0011, MC0015 i MC0018 oraz poziom Warning MC0004 są poprawne.
- Z kopią tabeli i blokadą zapisu: int→bigint, varchar(50)→(100) w utf8mb4, klucz obcy, kolumna STORED. MC0005, MC0006 i MC0013 są potwierdzone.
- MySQL egzekwuje `CHECK` od 8.0.16; wcześniej składnia była czytana i ignorowana ([dokumentacja](https://dev.mysql.com/doc/refman/8.0/en/create-table-check-constraints.html)).
- **Ograniczenie `CHECK` też kopiuje tabelę i blokuje zapis, a MC0012 na MySQL milczy** (`docs/rules/MC0012.md:52-56`). To pominięte ryzyko.
- AUTO_INCREMENT (MC0014) blokuje zapis; zmierzone surowym SQL, a nie operacją EF.

**SQL Server 2017, 2019, 2022 i 2025 — zmierzone 2026-12-22**, po akceptacji licencji. SqlServer EF 8.0.11, tabele po 1000 i 40 000 wierszy, edycje: Developer i Express (2017–2022), EnterpriseDeveloper i StandardDeveloper (2025). Rodzaj blokady, przepisanie, odczyt wszystkich wierszy i błąd 1712 są takie same we wszystkich wersjach i zależą tylko od edycji; liczba odczytów stron różni się między wersjami. „Przepisuje” znaczy: dziennik transakcji rośnie razem z tabelą, do kilku MB przy 40 000 wierszy.

| Reguła | Wynik pomiaru | Co z tego wynika |
|---|---|---|
| MC0001, MC0002 | blokada Sch-M, bez przepisania | jak na PostgreSQL |
| MC0003 | blokada S: w trakcie budowy odczyt działa, zapis stoi | potwierdzona |
| MC0003 z `ONLINE = ON` | w trakcie budowy odczyt działa, zapis w większości prób też; po zakończeniu silna blokada trzyma do `COMMIT` | rada działa tylko wtedy, gdy po indeksie nic już nie ma w transakcji |
| MC0004 | Sch-M i przepisanie w każdej edycji | potwierdzona |
| MC0005 | int→bigint, nvarchar(50)→(40), →`max`, →varchar(50), decimal(10,2)→(12,4): Sch-M i przepisanie. decimal(10,2)→(12,2) i (18,2): Sch-M i odczyt całej tabeli. nvarchar(50)→(100) i zmiana samego typu CLR: ani jedno, ani drugie | **pominięte ryzyko**: reguła milczy |
| MC0006, MC0012 | Sch-M (przy kluczu obcym na obu tabelach) i sprawdzenie wszystkich wierszy, z tabeli albo z indeksu; z `NOCHECK` bez sprawdzania | potwierdzone |
| MC0006, MC0012, rada | `WITH CHECK CHECK CONSTRAINT` bierze tę samą blokadę Sch-M i sprawdza wszystkie wiersze | **rada tylko przesuwa blokadę** |
| MC0011, Enterprise | stała, `GETUTCDATE()`, `GETDATE()`, `CURRENT_TIMESTAMP`, `SYSDATETIME()`, `SYSUTCDATETIME()`, `SYSDATETIMEOFFSET()`: bez przepisania | **fałszywy alarm**, gdy edycja jest znana |
| MC0011, Standard i Express | te same wartości: przepisanie | potwierdzona |
| MC0011, każda edycja | `NEWID()`, `NEWSEQUENTIALID()` i `nvarchar(max)` ze stałą: przepisanie | potwierdzona |
| MC0013, MC0014 | kolumna `PERSISTED` i identity: Sch-M i przepisanie; zwykła kolumna obliczana nie | **pominięte ryzyko**: reguły milczą |
| MC0015 | Sch-M na czas budowy indeksu, także odczyt stoi | **pominięte ryzyko**: reguła milczy |
| MC0018 | Sch-M, bez pracy rosnącej z tabelą | milczenie poprawne |

- Błąd 1712 pada przy indeksie i przy `ALTER COLUMN` z `ONLINE = ON` na Express 2017, 2019 i 2022 oraz na StandardDeveloper 2025. Na płatnej edycji Standard 2017–2022 nie mierzono; wniosek opiera się na tabelach edycji.
- `ADD CONSTRAINT … UNIQUE` i `ALTER COLUMN … NOT NULL` z `ONLINE = ON` z funkcjami Enterprise przepuszczają odczyt. Zapis na 2017 przechodził prawie zawsze, a na 2025 w ponad jednej czwartej prób czekał ponad 30 ms. Prób było od kilkunastu do kilkuset na operację, na obciążonej maszynie, więc e5 je powtarza. Zmierzone na Developer 2017 i EnterpriseDeveloper 2025 w trakcie operacji, na 200 000 wierszy.
- Generator EF nie wyłącza transakcji dla indeksu z `SqlServer:Online`, więc blokada po indeksie trwa do końca migracji, a na EF Core 9 do końca wspólnej transakcji. Sprawdzone na EF 8.0.11.
- Z dokumentacji: indeksy online i zmiana schematu online są tylko w Enterprise (tabele edycji 2017–2025); na innych edycjach pada błąd 1712. Express też ich nie ma. Dodanie kolumny NOT NULL z wartością domyślną, która jest stałą wykonania, jest od 2012 w Enterprise operacją tylko na metadanych, poza typami LOB, `xml`, `hierarchyid`, `geometry`, `geography` i CLR oraz przypadkiem, gdy wiersz przekroczyłby 8060 bajtów.
- Z dokumentacji: SQL Server 2025 ma darmowe edycje `StandardDeveloper` i `EnterpriseDeveloper`. W 2022 darmowa `Developer` ma funkcje Enterprise, więc zachowanie bez operacji online pokazuje tam Express. Licencja 2025 wymaga zgody Microsoftu na ujawnianie wyników benchmarków.
- Konfiguracja nie zna edycji (`Providers/DbProvider.cs:11`, `Configuration/ConfigFileDto.cs`), więc MC0003, MC0004 i MC0011 piszą „sprawdź swoją edycję” (`Providers/SqlServerProfile.cs:33-35,47-52,82-87`).

**Providery MySQL — zmierzone, chyba że napisano inaczej**
- Automatyczne wykrywanie zna tylko Pomelo — `Providers/ProviderDetector.cs:15-23`. Profil zawsze podaje migracji nazwę Pomelo — `Providers/MySqlProfile.cs:22`.

| Paczka | `ActiveProvider` | Adnotacja identity |
|---|---|---|
| Pomelo 8.0.3, 9.0.0 | `Pomelo.EntityFrameworkCore.MySql` | `MySql:ValueGenerationStrategy` |
| Microting 10.0.16, 11.0.1 | `Microting.EntityFrameworkCore.MySql` | `MySql:ValueGenerationStrategy` |
| Microting 9.0.x i 10.0.0–10.0.5 (z odczytu źródeł) | `Pomelo.EntityFrameworkCore.MySql` | ta sama |
| Oracle 8.x, 10.0.12 | `MySql.EntityFrameworkCore` | `MySQL:ValueGenerationStrategy` |

- MC0014 szuka adnotacji po dokładnej nazwie (`Rules/AddIdentityColumnRule.cs`, `FindAnnotation`), a Oracle zapisuje ją inną wielkością liter. Wniosek: dla tego providera reguła milczy; samej reguły na nim nie uruchomiono.
- README Pomelo odsyła do Microting dla EF Core 10 i nowszych. Oracle nie ma stabilnej wersji dla EF Core 11. Pomelo podaje tę samą nazwę dla MySQL i MariaDB, więc migracje nie zdradzają, na jaki serwer trafią.

**Zakres transakcji — zmierzone na PostgreSQL 17**
- EF Core 8.0.11, 10.0.15 i 11.0.0: osobna transakcja na każdą migrację, w `Migrate()` i w skrypcie.
- EF Core 9.0.1, 9.0.4 i 9.0.20: jedna transakcja na kolejne oczekujące migracje. Blokada z pierwszej jest widoczna w następnych. Polecenie z `suppressTransaction: true` zatwierdza to, co było przed nim, i działa poza transakcją; następne migracje tworzą nową wspólną grupę.
- Potwierdza to [lista zmian łamiących EF Core 9](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-9.0/breaking-changes#migrations-single-transaction) i [dotnet/efcore#35096](https://github.com/dotnet/efcore/issues/35096). Na MySQL zakres nie ma znaczenia dla blokad, bo DDL zatwierdza transakcję sam.
- MC0007 patrzy na jedną migrację i mówi o „całej transakcji” — `Rules/DataAndSchemaRule.cs:14-23`.
- CLI ładuje EF Core hosta zamiast wersji projektu (`src/MigrationGuard.Tool/MigrationsLoadContext.cs`), więc wersję trzeba czytać z referencji zestawu z migracjami.

**Korpus — z odczytu repozytoriów, bez budowania**
- Wybrano 13 projektów podstawowych i 4 rezerwowe (lista w decyzji 3). Czy się budują, nie sprawdzono.
- W 13 podstawowych jest 1816 plików migracji. Tekst `.Sql(` ma 392 z nich (21,6%), a z pomocniczymi metodami projektów 443 (24,4%). Między projektami od 0% do 81,6%. To liczba plików, także z `Down`, a nie operacji.
- Zmiana samego typu CLR oraz domyślne `now()` i `CURRENT_TIMESTAMP` występują w tych projektach, więc oba fałszywe alarmy dotyczą prawdziwego kodu. Ustalone wyszukiwaniem tekstu.

## Decyzje

**1. Zasada dowodu i poziomów**
- Fakt o silniku wolno zakodować, gdy podaje go oficjalna dokumentacja albo potwierdza pomiar laboratorium. Przy sprzeczności reguła opisuje to, co zmierzono, a strona reguły podaje oba źródła — źródło: zadanie pkt 1 i 3; pełnomocnictwo. Zmienia to „Rule facts policy”, więc powstaje ADR-006.
- Definicje:
  - **Error** wolno nadać, gdy zachodzi jeden z trzech skutków: operacja psuje działającą poprzednią wersję aplikacji (MC0001, MC0002); blokuje odczyt albo zapis na czas, który rośnie z tabelą; na wskazanej konfiguracji na pewno się nie wykona. Drugi i trzeci skutek wymaga potwierdzenia laboratorium na każdej wspieranej wersji silnika, na której reguła działa. Korpus nie może zawierać znanego, nienaprawionego fałszywego alarmu tej reguły na tym silniku; kształt niepewny trzeba rozstrzygnąć przed wydaniem, a nierozstrzygnięty liczy się jak fałszywy.
  - **Warning** wymaga potwierdzonego skutku i mniej niż 10% fałszywych alarmów w korpusie. Znaleziska niepewne liczą się jak fałszywe.
  - **Info** dostaje reguła, która nie spełnia żadnego z tych warunków, albo zostaje usunięta, jeżeli nie niesie informacji.

  Źródło: zadanie pkt 3; pełnomocnictwo. Próg 10% stosuje Google dla sprawdzeń w recenzji kodu ([Software Engineering at Google, rozdz. 20](https://abseil.io/resources/swe-book/html/ch20.html)); definicja fałszywego alarmu jest inna, bo reakcji programistów nie da się zmierzyć na korpusie.
- Zasada działa dla pary reguła i silnik, a gdy trzeba, także dla kształtu operacji. Ta sama reguła może mieć inny poziom na innym silniku, tak jak dziś MC0003 — źródło: istniejące profile.
- Korpus może tylko obniżyć poziom. Podniesienie jest osobną decyzją zapisaną w ADR-006 — źródło: pełnomocnictwo. Mało fałszywych alarmów nie dowodzi, że skutek jest poważny.
- Mniej niż 20 niezależnych znalezisk albo mniej niż 3 projekty to mała próba. Raport oznacza ją, a poziom zostaje przy wyniku laboratorium; reguła bez wiersza w laboratorium zostaje przy obecnym poziomie — źródło: pełnomocnictwo. Liczba 20 to najmniejsza próba, w której dwa błędy dają próg 10%.
- MC0008–MC0010, MC0016 i MC0017 nie mówią o blokadzie, więc nie mają wiersza w laboratorium. Ich poziom ustala korpus. Macierz wymienia je z powodem — źródło: pełnomocnictwo. MC0007 dostaje w laboratorium tylko dowód zakresu transakcji.
- MC0008 i MC0011 działają tylko na tabelach z `largeTables`, więc ich próg liczy się z drugiego przebiegu korpusu, w którym wszystkie tabele są duże. Dla pozostałych reguł liczy się przebieg domyślny — źródło: `Rules/AddNotNullColumnRule.cs:25`; pełnomocnictwo.
- Do wydania 0.8.0 Error opiera się na laboratorium. Error bez pomiaru spada do Warning już w 0.7.0 — źródło: pełnomocnictwo. Po próbach z 2026-12-22 żadna para reguła i silnik z poziomem Error nie jest bez pomiaru.

**2. Laboratorium**
- Powstaje program konsolowy `tests/MigrationGuard.LockLab`, a nie projekt testowy. `dotnet test` nie wymaga więc Dockera — źródło: pełnomocnictwo.
- Laboratorium bierze operacje EF Core, czyli to samo wejście co reguły, i zamienia je na SQL generatorem providera. Ręczny SQL jest dozwolony tylko dla kroków z rad narzędzia i jest w wyniku oznaczony — źródło: zadanie pkt 1; pełnomocnictwo.
- Dla każdego przypadku zapisuje: najsilniejszą blokadę na każdej tabeli, czy przeczytano całą tabelę, czy ją przepisano, czy próbny odczyt i zapis z innego połączenia przechodzi oraz czy praca rośnie z tabelą (dwa rozmiary) — źródło: zadanie pkt 1.
- Metoda dla PostgreSQL: DDL w otwartej transakcji, odczyt `pg_locks`, porównanie pliku tabeli i zdarzenia `table_rewrite`, licznik skanów. Każdy pomiar ma świeże połączenie, bo statystyki tej samej sesji zawyżyły w próbie licznik skanów — źródło: pomiar. Zdarzenie `table_rewrite` jest z dokumentacji i nie było w próbie.
- Metoda dla MySQL: to samo polecenie z dopisanym `ALGORITHM` i `LOCK`, od najlżejszego wariantu. Serwer odrzuca wariant, którego nie obsługuje, więc pierwszy przyjęty jest wynikiem. Przebudowę pokazuje zmiana identyfikatora tabeli w `innodb_tables` — źródło: pomiar. Blokad nie da się odczytać przed zatwierdzeniem, bo DDL zatwierdza się sam.
- Wersje: PostgreSQL 15–19, MySQL 8.4 i 9.7, SQL Server 2017, 2019, 2022 i 2025. Kryterium: producent wspiera wersję w dniu wydania narzędzia, a dla MySQL jest to wydanie LTS. Wydania Innovation, np. MySQL 26.10, są pominięte, bo ich wsparcie kończy się z następnym wydaniem — źródło: zadanie („wspieranej wersji”); pełnomocnictwo.
- Program buduje się na dwa zestawy paczek: `net8.0` z EF Core 8 (Npgsql 8, Pomelo 8, SqlServer 8) i `net11.0` z EF Core 11 (Npgsql 11, Microting 11, SqlServer 11). Wzorcem macierzy jest EF Core 8, najniższa obsługiwana wersja. Gdy EF Core 11 daje dla przypadku inny SQL, przypadek mierzy się także dla niego i oba wiersze są w macierzy — źródło: pełnomocnictwo; jeden build nie pomieści obu wersji EF Core.
- Każda reguła o blokadach ma przypadek, w którym zgłasza, i przypadek, w którym milczy. Każda jej rada też ma przypadek: pokazuje on, że rada unika tego, przed czym reguła ostrzega — źródło: pełnomocnictwo; pomiar wykazał trzy nieskuteczne rady.
- Porównanie reguły z pomiarem daje jeden z pięciu wyników: potwierdzone, fałszywy alarm, pominięte ryzyko, poprawne milczenie, nie zmierzono. Wynik „nie zmierzono” jest zawsze widoczny w macierzy — źródło: zadanie („nie ukryć wynik”).
- Wynik trafia do repo jako JSON na silnik, wersję i edycję oraz jako strona `docs/evidence/lock-matrix.md`, generowana z tych plików. JSON zawiera dokładną wersję serwera, wersję providera, SQL i obserwacje — źródło: zadanie („publiczna macierz”); pełnomocnictwo.
- Czasów nie publikujemy dla żadnego silnika — źródło: licencja SQL Server 2025 Developer; pełnomocnictwo. O blokadzie mówi rodzaj blokady i skan, a czas zależy od maszyny.
- Zwykły test bez Dockera porównuje reguły z zapisanym JSON i sprawdza, że strona odpowiada plikom. Znane rozbieżności są jawną listą z numerem etapu, który je usuwa. Wpisy przypisane do e2–e5 znikają najpóźniej w e5, a nowa rozbieżność daje czerwony test. Osobną kategorią, widoczną w macierzy, jest „pominięte ryzyko, decyzja w c4”; na start ma jeden wpis: klucz obcy wewnątrz `CREATE TABLE` — źródło: pełnomocnictwo.
- Osobny workflow uruchamia laboratorium na PR, który zmienia reguły, profile albo laboratorium, raz w tygodniu i ręcznie. Porównuje nowy wynik z plikami w repo, pomijając numer poprawki serwera. Różnica daje czerwone zadanie i artefakt z nowym JSON; workflow niczego nie commituje — źródło: zadanie pkt 1; pełnomocnictwo.
- Kontenery uruchamia Testcontainers — źródło: pełnomocnictwo. To samo polecenie działa wtedy lokalnie i w CI. To zależność tylko programu laboratorium, zapisana jako wyjątek w `docs/SPEC.md` §8.

**3. Korpus**
- Lista podstawowa, przypięta do pełnego SHA (źródło: zadanie pkt 2; wybór projektów: pełnomocnictwo):

| Projekt | SHA | Licencja | Silnik | EF Core |
|---|---|---|---|---|
| bitwarden/server | `b256b8d46f7e28dc675b5e0ff8b650496cef5300` | AGPL-3.0 dla `util/` | PostgreSQL, MySQL | 8 |
| btcpayserver/btcpayserver | `afcbea155e772b75b4674f9ad6a75c1e73f697f4` | MIT | PostgreSQL | 10 |
| Valour-Software/Valour | `fe3d137dc421d69f2f718712e92340b6c0f0cbf5` | AGPL-3.0 | PostgreSQL | 10 |
| OpenShock/API | `22d508ac930cf9d61c0387db06d04c384ac7b465` | AGPL-3.0 | PostgreSQL | 11 |
| bcgov/healthgateway | `6e9743507f8ff1a74a1f7c4a19cb6b48cc8f11d7` | Apache-2.0 | PostgreSQL | 10 |
| digdir/dialogporten | `a2b41ef88e4310c203624343a737af16f53c153d` | MIT | PostgreSQL | 10 |
| eclipse-tractusx/portal-backend | `07adb978fb749d01913e7ceea7d3ff15b5b9cdb7` | Apache-2.0 | PostgreSQL | 10 |
| dfe-analytical-services/explore-education-statistics | `42f723b05d7b371857c1c29c56b7badec2bdfb68` | MIT | SQL Server, PostgreSQL | 10 |
| Informatievlaanderen/organisation-registry | `5a8244018a54b59e4690bdb77ec5297e13361156` | EUPL-1.2 | SQL Server | 10 |
| Blazam-App/BLAZAM | `1486f847ff1460a1a2d6f0c7c344a80399f0bd27` | MIT z dopisanym akapitem | SQL Server, MySQL | 10 |
| Sitecore/Mvp.Selections.Api | `366a4189bc0c721b4474416d785f1f90dfa8788c` | MIT | SQL Server | 10 |
| ErsatzTV/legacy | `ab48118aec1e07e0a8d0b74373f45d3b7a8f76b2` | Zlib | MySQL | 10 |
| PiranhaCMS/piranha.core | `90f9636b10f9e80b2bfaf7c45daa61d01d012f5a` | MIT | SQL Server, PostgreSQL, MySQL | 8 i 9 |

  Piranha jest na liście podstawowej, bo bez niej nie byłoby EF Core 9. Jej ostatnia migracja jest z 2021 r.; raport to zaznacza.

  Rezerwa: space-wizards/space-station-14 `97ab05f6581262765288579527b4defd615cf13b` (kod MIT, PostgreSQL), TASVideos/tasvideos `b5218d2bd971986787dd24836b9da2cdd6fcb84b` (GPL-3.0, PostgreSQL), elsa-workflows/elsa-core `7340c785f683b96a7e64b401e7ee66fc6d691ff4` (MIT, trzy silniki, EF Core 9 i 10), LBPUnion/ProjectLighthouse `ac9dc7bcbf87bf5478d3f53cd7e4d2567cb7414e` (AGPL-3.0, MySQL, EF Core 8).

  Co budować (z odczytu plików, bez próby; obraz SDK jest przypięty w manifeście osobno dla projektu):

| Projekt | Projekt migracji | DbContext | SDK i przeszkody |
|---|---|---|---|
| bitwarden/server | `util/PostgresMigrations`, `util/MySqlMigrations` | DatabaseContext | 10.0.103, latestFeature; własny MSBuild SDK z nuget.org |
| btcpayserver | `BTCPayServer.Data` | ApplicationDbContext | 10; pierwsza migracja to skonsolidowany skrypt SQL |
| Valour | `Valour/Database` | ValourDb | 11.0.100 |
| OpenShock/API | `Common` | MigrationOpenShockContext | 11.0.101, latestMinor; build woła `git rev-parse HEAD`, więc potrzebuje `git` i `.git` |
| healthgateway | `Apps/Database/src` | GatewayDbContext | 11.0.100, latestMajor (`Apps/global.json`) |
| dialogporten | `src/Digdir.Domain.Dialogporten.Infrastructure` | DialogDbContext | dokładnie 10.0.405 |
| portal-backend | `src/portalbackend/PortalBackend.Migrations` | PortalDbContext | 10; 15 projektów zależnych |
| explore-education-statistics | `src/GovUk.Education.ExploreEducationStatistics.Admin` | ContentDbContext, UsersAndRolesDbContext | 10.0.405, latestMinor; 20 projektów; drugi kanał NuGet, w tych projektach nieużywany |
| | `src/GovUk.Education.ExploreEducationStatistics.Data.Model` | StatisticsDbContext | jak wyżej; 2 projekty |
| | `src/GovUk.Education.ExploreEducationStatistics.Public.Data.Model` | PublicDataDbContext | jak wyżej; 2 projekty |
| organisation-registry | `src/OrganisationRegistry.SqlServer` | OrganisationRegistryContext | 10.0.111, latestFeature |
| BLAZAM | `BLAZAMDatabase` | SqlDatabaseContext, MySqlDatabaseContext | 10 |
| Mvp.Selections.Api | `src/Mvp.Selections.Data` | Context | 10; dodatkowy publiczny kanał NuGet, nieużywany |
| ErsatzTV/legacy | `ErsatzTV.Infrastructure.MySql` | TvContext | 10.0.0, latestMinor; nie pobierać podmodułów |
| piranha.core | `data/Piranha.Data.EF.SQLServer`, `.PostgreSql`, `.MySql` | SQLServerDb, PostgreSqlDb, MySqlDb | 8 i 9; analizować `net9.0` |

- Korpus jest gotowy, gdy przeanalizowano co najmniej 10 projektów, w tym po co najmniej 3 z PostgreSQL, SQL Server i MySQL oraz co najmniej jeden z EF Core 9. Projekt, którego nie da się zbudować, zostaje w manifeście z powodem i zastępuje go rezerwa — źródło: zadanie pkt 2 (≥10); podział: pełnomocnictwo.
- Projekty wybrano celowo, a nie losowo. Raport mówi to w pierwszym akapicie i nie uogólnia liczb na wszystkie projekty EF Core — źródło: sposób doboru.
- **Bezpieczeństwo.** Już samo przywrócenie paczek i build obcego projektu wykonuje jego kod, a analiza wykonuje jego migracje — źródło: ADR-002; zadanie. Dlatego:
  1. Obcy kod działa tylko w jednorazowym kontenerze z obrazem SDK przypiętym skrótem, bez dostępu do gniazda Dockera, jako zwykły użytkownik, z `--cap-drop ALL` i `no-new-privileges`, z limitem pamięci, procesów i czasu. Katalog roboczy leży na osobnym systemie plików o stałym rozmiarze, zamontowanym z pliku; to on ogranicza dysk.
  2. Faza pobrania: kontener jest w sieci Dockera typu `internal`, czyli bez wyjścia na zewnątrz. Jedyną drogą jest kontener pośredniczący (proxy HTTPS) z listą dozwolonych nazw: `github.com`, `codeload.github.com`, `api.nuget.org` i kanały wpisane w manifeście przy danym projekcie. Adresy IP, sieci prywatne i adres metadanych chmury są przez to niedostępne. Sekretów, tokenów i plików tego repozytorium w kontenerze nie ma. Kod pobierany jest po pełnym SHA, a skrypt sprawdza, że dostał ten SHA.
  3. Faza budowania i analizy: `--network none`. Runner narzędzia jest zamontowany tylko do odczytu.
  4. Z kontenera wychodzi jeden plik JSON. Zadanie, które go czyta, traktuje go jako dane niezaufane: sprawdza rozmiar i schemat, a tekst koduje przed wstawieniem do Markdown.
  5. Workflow z obcymi projektami ma tylko `contents: read`, checkout bez zapisanych poświadczeń, nie używa sekretów ani pamięci podręcznej i uruchamia się wyłącznie ręcznie, z dowolnej gałęzi tego repozytorium, nigdy z PR. Raport powstaje w osobnym zadaniu, które nie uruchamia obcego kodu.
  6. Izolację sprawdza przy każdym PR, który ją zmienia, nasz własny projekt testowy udający wrogi. To nie jest obcy kod, więc może działać na `pull_request`.
  7. Na maszynie programisty obcych projektów się nie buduje, także w lokalnym Dockerze — źródło: decyzja właściciela 2026-12-22.

  Źródło: zadanie („kontener bez sekretów, przypięte commity, licencje”); pełnomocnictwo.
- **Licencje.** W repo są tylko: adres, SHA, licencja, ścieżka projektu, nazwa kontekstu, identyfikator migracji, numer operacji, kształt operacji i nasz werdykt. Cudzego kodu, treści surowego SQL, zbudowanych plików ani nazw tabel i kolumn nie zapisujemy ani nie publikujemy jako artefaktu; raport prowadzi do pliku w oryginalnym repozytorium — źródło: zadanie; pełnomocnictwo.
- **Kształt operacji** to reguła, silnik, rodzaj operacji i cechy, od których zależy prawdziwość komunikatu: typy przed i po, klasa wyrażenia domyślnego (stała, pozycja zamkniętej listy, znane volatile, inne), czy tabela powstała w tej samej migracji. Treści wyrażenia nie zapisujemy, bo to fragment cudzego kodu; wyrażenia z klasy „inne” rozróżnia skrót treści. Werdykt zapada raz na kształt, a liczy się tyle razy, ile kształt wystąpił — źródło: pełnomocnictwo. Setki identycznych operacji nie wymagają setek ocen.
- **Fałszywy alarm** to znalezisko, dla którego zachodzi co najmniej jedno: komunikat jest nieprawdziwy dla tej operacji, silnika i wersji; ryzyko nie może wystąpić (np. tabela powstała w tej samej migracji); migracja już stosuje radę. Zakładamy wdrożenie bez przestoju i wypełnioną tabelę — źródło: pełnomocnictwo. Bez tego założenia każda reguła blokad byłaby fałszywa dla pustej tabeli.
- Prawdziwość twierdzeń o blokadach bierze się z macierzy, nie z opinii. Pozostałe kształty ocenia się według spisanych kryteriów, a drugi odczyt robi świeża sesja, która nie widzi pierwszego. Rozbieżność znaczy „niepewne”. Raport mówi, że oba odczyty zrobił model językowy, dopóki nie sprawdzi ich człowiek — źródło: pełnomocnictwo.
- MC0001 i MC0002: skoro nie wiadomo, co było w poprzednim wydaniu aplikacji, znalezisko jest prawdziwe, gdy kolumna albo tabela była w modelu poprzedniej migracji i nie powstała w tej samej. Raport zaznacza to założenie — źródło: pełnomocnictwo.
- Drugi przebieg traktuje wszystkie tabele jako duże, bo inaczej MC0008 i MC0011 milczą. Raport pokazuje go osobno; poziom tych dwóch reguł liczy się z niego (decyzja 1) — źródło: `Rules/AddNotNullColumnRule.cs:25`; pełnomocnictwo.
- Pary silników tego samego projektu mają te same migracje. Do liczby niezależnych znalezisk para liczy się raz na silnik, a do liczby projektów raz — źródło: pełnomocnictwo.
- Raport `docs/evidence/corpus-report.md` podaje dla każdej reguły i silnika: znaleziska, prawdziwe, fałszywe, niepewne, liczbę projektów i odsetek; osobno na projekt i medianę. Surowy SQL podaje na dwa sposoby: odsetek migracji z co najmniej jednym `SqlOperation` w `Up` i odsetek operacji, osobno rozpoznany i nierozpoznany przez MC0010 — źródło: zadanie pkt 2; definicja nierozpoznanego SQL z wydania 0.6.0.
- Runner używa wnętrza narzędzia z bieżącego commita, więc raport mierzy dokładnie to, co wychodzi w wydaniu. Uruchamia się go ręcznie przed każdym wydaniem, które zmienia reguły; harmonogramu nie ma, bo przypięty korpus zmienia wynik tylko wtedy, gdy zmieniają się reguły — źródło: pełnomocnictwo.

**4. Poprawki reguł, które wymusił pomiar**

| Reguła | Dziś | Po zmianie |
|---|---|---|
| MC0005, wszystkie silniki, które ją mają | Error, gdy zmienił się tylko typ CLR | milczy, gdy oba typy kolumny są podane i takie same |
| MC0005, PostgreSQL, timestamptz↔timestamp w obie strony | Error „przepisuje tabelę” | Warning: przepisuje, chyba że strefa czasowa sesji to UTC |
| MC0011, PostgreSQL 11+ | każde `DefaultValueSql` to ryzyko | milczy dla wyrażeń z zamkniętej listy; dla znanych volatile ostrzega wprost; dla nieznanych pisze „może przepisać” |
| MC0012, MySQL od wersji głównej 8 | milczy | Error: kopiuje tabelę i blokuje zapis |
| wszystkie reguły blokad poza MC0003 | zgłaszają też dla tabeli utworzonej w tej samej migracji | milczą dla nowej tabeli; MC0006 tylko wtedy, gdy nowe są obie tabele |
| MC0018, PostgreSQL | Error | Warning: krótka blokada, która może stanąć w kolejce za długim zapytaniem |
| MC0005, SQL Server | milczy | Error: blokuje odczyt i zapis, a tabela jest czytana albo przepisywana; milczy przy tym samym typie i przy wydłużeniu `nvarchar(n)` poza `max` |
| MC0013, MC0014, SQL Server | milczą | Error: przepisanie pod Sch-M |
| MC0015, SQL Server | milczy | Error: budowa indeksu pod Sch-M; rada na Enterprise: `ONLINE = ON` |
| MC0006, MC0012, SQL Server | rada: `NOCHECK`, potem `CHECK CHECK` „poza szczytem” | rada mówi wprost, że drugi krok bierze tę samą blokadę i sprawdza wszystkie wiersze, więc wymaga okna serwisowego |
| MC0003, SQL Server | rada: `ONLINE = ON` | rada dodaje: indeks jako ostatnia operacja migracji, a na EF Core 9 wdrożenie osobno |
| MC0004, MC0006, MC0012, PostgreSQL | rada bez podziału na transakcje | `VALIDATE` w osobnej migracji i osobnej transakcji (decyzja 6) |

  Źródło: pomiary ze „Stanu obecnego”; zadanie („jeżeli pomiar podważy regułę”); poziomy z decyzji 1.
- MC0011 na PostgreSQL ma trzy stany zamiast dwóch: nie przepisuje, przepisuje, nie wiadomo. Wyrażenie porównuje się w całości, po ujednoliceniu wielkości liter i odstępów, z dwiema zamkniętymi listami. To dopasowanie jak `Ops.IsOwnAdvice`, a nie parser SQL — źródło: pełnomocnictwo; zakaz parsowania w `docs/SPEC.md` §8. Każda pozycja ma przypadek w laboratorium.
  - Nie przepisują: `now()`, `CURRENT_TIMESTAMP`, `CURRENT_DATE`, `transaction_timestamp()`, `statement_timestamp()`; `now()` i `CURRENT_TIMESTAMP` z `AT TIME ZONE 'utc'`; literał liczbowy, `true`, `false`; literał tekstowy bez apostrofu w środku, także z rzutowaniem na `text`, `jsonb`, `uuid`, `date`, `timestamp`, `timestamptz`, `interval`, `numeric` albo tablicę `int[]`, `text[]`, `uuid[]`. Rzutowanie na inny typ, w tym domenę, to „nie wiadomo”.
  - Przepisują: `clock_timestamp()`, `gen_random_uuid()`, `uuidv7()`, `random()`, `nextval(…)` z literałem.
- MC0012 na MySQL nie działa dla `providerVersion` niższego niż 8, bo stare wersje ignorują `CHECK`. Strona reguły podaje dokładną granicę 8.0.16 — źródło: dokumentacja MySQL; profil zna tylko główny numer.
- Warunek nowej tabeli jest jednym wspólnym sprawdzeniem używanym przez MC0003–MC0006, MC0011–MC0015 i MC0018. Bez niego każda z tych reguł ma znany fałszywy alarm, a decyzja 1 wyklucza wtedy Error — źródło: decyzje 1 i 3; wzorzec `Rules/CreateIndexRule.cs:23-30`.
- MC0006 na PostgreSQL i MySQL spełnia warunki Error, ale zostaje Warning. Podniesienie przerwałoby cudze buildy bez liczb z korpusu; decyzja zapada w c4 — źródło: decyzja 1.
- Poprawki dla SQL Server robi e5, pozostałe e2 i e3 — źródło: podział etapów.
- MC0003 i MC0004 na SQL Server spełniają warunki Error, ale zostają Warning do decyzji w c4, tak jak MC0006. Reguły, które dotąd milczały, dostają od razu poziom, jaki mają na innych silnikach — źródło: decyzja 1; pełnomocnictwo.
- Lista bezpiecznych zmian typu na SQL Server zawiera tylko to, co zmierzono. e5 mierzy jeszcze `varchar(n)` i `varbinary(n)`; do tego czasu są poza listą — źródło: decyzja 1.
- Komunikat MC0005 dla SQL Server mówi „czyta albo przepisuje całą tabelę pod Sch-M”, a nie „przepisuje”, bo zmiana precyzji `decimal` w pomiarze tylko czytała — źródło: pomiar. MC0014 rozpoznaje na SQL Server adnotację `SqlServer:Identity` — źródło: pomiar (generator EF).
- Rada MC0015 dla PostgreSQL zostaje bez zmian, bo pomiar ją potwierdził — źródło: „Stan obecny”.

**5. Edycja SQL Server i providery MySQL**
- Klucz `edition` w `migrationguard.json` i `DbProvider.SqlServer(2022, SqlServerEdition.Standard)`. Wartości: `enterprise` i `standard`. Dokumentacja mówi, że Developer i Evaluation to `enterprise`, a Web i Express to `standard` — źródło: zadanie pkt 4; wartości z tabel edycji.
- `edition` bez `"provider": "sqlserver"`, także gdy providera w ogóle nie podano, albo z nieznaną wartością to błąd konfiguracji, kod 2. Brak `edition` zachowuje dzisiejsze teksty z prośbą o sprawdzenie edycji — źródło: konwencja `ConfigLoader` (nieznany klucz to błąd); pełnomocnictwo. Automatyczne wykrywanie tworzy własny profil i zgubiłoby edycję.
- Skutki edycji:

| Reguła | `enterprise` | `standard` |
|---|---|---|
| MC0003, zwykły indeks | rada: online | rada: okno serwisowe, bez `ONLINE` |
| MC0003, adnotacja `SqlServer:Online` | milczy | zgłasza: migracja się nie wykona (błąd 1712) |
| MC0004 | rada: od wersji 2016 `ALTER COLUMN … ONLINE = ON`, wcześniej okno serwisowe | rada: okno serwisowe |
| MC0005 | rada: `ALTER COLUMN … ONLINE = ON` od wersji 2016 | rada: nowa kolumna i przenoszenie danych partiami albo okno serwisowe |
| MC0015 | rada: `ADD CONSTRAINT … WITH (ONLINE = ON)` | rada: okno serwisowe |
| MC0011, stała wykonania i typ spoza wyłączonych | milczy od wersji 2012 | zgłasza |
| MC0011, wartość niestała, nieznana albo typ wyłączony | zgłasza | zgłasza |

  Źródło: tabele edycji i strona `ALTER TABLE`; zadanie pkt 4. Zgłoszenie o błędzie 1712 ma poziom Error: potwierdza go pomiar na 2025 z `StandardDeveloper` i na 2017–2022 z Express, która też nie ma operacji online.
- Stałą wykonania na SQL Server jest każde `DefaultValue`, a z wyrażeń SQL tylko pozycje osobnej zamkniętej listy T-SQL: literał liczbowy, literał tekstowy (także `N'…'`), `GETUTCDATE()`, `GETDATE()`, `CURRENT_TIMESTAMP`, `SYSDATETIME()`, `SYSUTCDATETIME()` i `SYSDATETIMEOFFSET()`. `NEWID()` i `NEWSEQUENTIALID()` są poza listą — źródło: strona `ALTER TABLE` (przykłady stałej: napis i `GETUTCDATE()`, przykład niestałej: `NEWID()`); pomiar na czterech wersjach.
- Obsługiwane providery MySQL: Pomelo 8 i 9, Microting 9–11, Oracle 8–10. Wszystkie trzy wykrywa się automatycznie, a README ma ich listę z wersjami — źródło: zadanie pkt 4.
- Migracja dostaje `ActiveProvider` równy nazwie, którą podaje paczka z referencji zestawu, także gdy konfiguracja mówi tylko `mysql`. Dzięki temu warunek `if (ActiveProvider == …)` w migracji działa jak przy wdrożeniu. Bez rozpoznanej referencji zostaje nazwa Pomelo — źródło: pełnomocnictwo; `src/MigrationGuard.Core/MigrationLoader.cs:83`.
- MC0014 zna obie nazwy adnotacji identity — źródło: pomiar.
- Dwa providery MySQL naraz w referencjach to nadal niejednoznaczność: narzędzie nie zgaduje — źródło: `ProviderDetector.cs:41-42`. Ta zasada dotyczy wykrywania; przy jawnym `mysql` narzędzie zostaje przy nazwie Pomelo i dodaje notatkę.
- MariaDB nie jest obsługiwana. Notatka o wykryciu i README mówią, że reguły opisują MySQL i że z migracji nie da się poznać serwera — źródło: komentarz klasy `MySqlProfile`; pomiar.

**6. Zakres transakcji**
- Loader zapisuje w `MigrationInfo.EfCoreVersion` wersję `Microsoft.EntityFrameworkCore.Relational` z referencji zestawu z migracjami, tym samym sposobem co `ProviderPackageVersion` z wydania 0.6.0. Wersja paczki providera się do tego nie nadaje: zestaw Oracle ma numer 26.10 — źródło: zadanie pkt 5; plan 0.6.0.
- Rada o osobnej transakcji ma stałą część: „`VALIDATE` w następnej migracji”. Dla EF Core 9 i dla nieznanej wersji reguła dopisuje do rady zdanie: EF Core 9 łączy oczekujące migracje w jedną transakcję, więc dodaj `suppressTransaction: true` albo wdróż tę migrację osobno — źródło: pomiar; zadanie pkt 5.
- Sama rada „następna migracja” bez tego zdania byłaby na EF Core 9 nieskuteczna, a `suppressTransaction` wszędzie bez powodu osłabiłby atomowość migracji na pozostałych wersjach — źródło: pełnomocnictwo.
- MC0007 na EF Core 9 z PostgreSQL albo SQL Server ocenia grupę migracji, które trafią do jednej transakcji: migracja zmieniająca dane w grupie, w której inna zmienia schemat, dostaje komunikat z nazwą tej drugiej. Liczba znalezisk i poziom się nie zmieniają, bo zmiana danych jest zgłaszana już dziś — źródło: zadanie pkt 5; `Rules/DataAndSchemaRule.cs:16-23`.
- Kontrakt: CLI z `--baseline-ref` ustawia w `AnalysisOptions` informację, że analizowane migracje zostaną wdrożone razem. Silnik liczy wtedy grupy i udostępnia je regułom przez `AnalysisContext` jako listę innych migracji, które dzielą transakcję ze wskazaną. Domyślnie lista jest pusta, więc własne reguły i `MigrationCheck` działają jak dziś — źródło: pełnomocnictwo; reguła dostaje jedną migrację i kontekst (`Rules/DataAndSchemaRule.cs:14`), a cała historia projektu nie jest jedną transakcją (ADR-004).
- Granicę grupy wyznacza operacja, która działa poza transakcją: `SqlOperation` z `suppressTransaction: true`, na PostgreSQL także indeks z adnotacją `Npgsql:CreatedConcurrently` i jego usunięcie według warunku wersji z 0.6.0. Operacje przed nią należą do dotychczasowej grupy, reszta tej migracji ma własną transakcję, a następna migracja zaczyna nową grupę — źródło: pomiar.
- MySQL jest wyłączony z obu zmian — źródło: DDL zatwierdza transakcję niejawnie.

**Wspólne**
- Wersje 0.7.0 i 0.8.0 to minor, bo nowe i podniesione reguły mogą przerwać czyjś build — źródło: polityka wersji z planu 0.6.0.
- Strony w `docs/evidence/`, ADR i komunikaty po angielsku, plan i `docs/NOTES.md` po polsku. README linkuje do dowodów i nie porównuje z innymi narzędziami — źródło: konwencja repo; ograniczenie zadania.

## Zmiany

**0.7.0**
- Program laboratorium: przypadki, metody pomiaru dla trzech silników, zapis JSON, generator strony, porównanie z repo — nowy `tests/MigrationGuard.LockLab/`, `MigrationGuard.sln`. Program ma `IsPackable=false`, bo wydanie pakuje całe rozwiązanie (`.github/workflows/release.yml`, `dotnet pack MigrationGuard.sln`).
- Dostęp do wnętrza narzędzia dla przyszłego runnera korpusu, dodany z góry, żeby c2 nie zmieniał katalogu, w którym pracują e3 i e4 — `src/MigrationGuard.Tool/MigrationGuard.Tool.csproj`.
- Wyniki i macierz — nowe `docs/evidence/lock-matrix.md`, `docs/evidence/data/`.
- Test zgodności reguł z wynikami, bez Dockera — nowy `tests/MigrationGuard.Evidence.Tests/`.
- Workflow laboratorium — nowy `.github/workflows/lock-lab.yml`.
- ADR-006 „Evidence for rules and severities”; `docs/SPEC.md` §5 (zasada faktów), §8 (wyjątek dla Testcontainers) — `docs/adr/`, `docs/SPEC.md`.
- Poprawki reguł z decyzji 4 — `src/MigrationGuard.Core/Rules/` (reguły MC0003–MC0006, MC0011–MC0015, MC0018 i `Ops.cs`), `Providers/ProviderProfile.cs`, `PostgreSqlProfile.cs`, `MySqlProfile.cs`, `docs/rules/`.
- Wersja EF Core w `MigrationInfo`, grupy transakcji, rady zależne od wersji — `MigrationInfo.cs`, `MigrationLoader.cs`, `AnalysisContext.cs`, `Engine/AnalysisOptions.cs`, `Engine/MigrationAnalyzer.cs`, `src/MigrationGuard.Tool/ToolRunner.cs`, `Rules/DataAndSchemaRule.cs`, `Providers/`, `docs/rules/`, `docs/SPEC.md` §5.
- Providery MySQL — `Providers/ProviderDetector.cs`, `MySqlProfile.cs`, `Rules/AddIdentityColumnRule.cs`, `MigrationLoader.cs`, `src/MigrationGuard.Testing/MigrationCheck.cs`, `src/MigrationGuard.Tool/ToolRunner.cs`; fixture'y Pomelo, Microting i Oracle — nowe projekty w `tests/`.
- Edycja — `Providers/DbProvider.cs`, `SqlServerProfile.cs`, nowy typ `SqlServerEdition`, `Configuration/ConfigFileDto.cs`, `ConfigLoader.cs`, `Rules/CreateIndexRule.cs`, `AddNotNullColumnRule.cs`, `docs/SPEC.md` §4.
- README (macierz, edycja, lista providerów, zakres transakcji), nota wydania, notatki, wersja — `README.md`, `docs/releases/v0.7.0.md`, `docs/NOTES.md`, `Directory.Build.props`.

**0.8.0**
- Manifest i kryteria oceny — nowe `corpus/manifest.json`, `corpus/README.md`; werdykty — nowe `corpus/verdicts/`.
- Runner (`IsPackable=false`) i skrypt izolacji — nowe `tools/MigrationGuard.Corpus/`, `corpus/run/`.
- Workflow — nowy `.github/workflows/corpus.yml`.
- Raport — nowy `docs/evidence/corpus-report.md`, dane w `docs/evidence/data/`.
- Test poziomów: dla każdej pary reguła i silnik liczy najwyższy dozwolony poziom z macierzy i z werdyktów i porównuje z poziomem, który reguła nadaje — `tests/MigrationGuard.Evidence.Tests/`.
- Korekty reguł i poziomów według raportu — `src/MigrationGuard.Core/Rules/`, `Providers/`, `docs/rules/`; wynik w ADR-006.
- README, nota wydania, notatki, wersja — jak wyżej, `docs/releases/v0.8.0.md`.

**Zmiany łamiące do noty 0.7.0:** MC0012 zgłasza Error na MySQL; MC0018 na PostgreSQL to Warning; MC0005 i MC0011 milczą w opisanych przypadkach, a timestamptz↔timestamp to Warning; projekty z Microting i Oracle są wykrywane jako MySQL, więc dostaną znaleziska, których dotąd nie było; `ActiveProvider` w migracjach MySQL odpowiada paczce; nowi albo zmienieni członkowie w `ProviderProfile` (stan MC0011, poziomy MC0005 i MC0018), `MigrationInfo`, `AnalysisContext`, `AnalysisOptions` i `DbProvider`; reguły blokad milczą dla tabel utworzonych w tej samej migracji; MC0005, MC0013, MC0014 i MC0015 zgłaszają Error na SQL Server.

## Przepływ

```mermaid
flowchart TD
    subgraph Laboratorium
      O[Operacje EF Core]:::add --> G[Generator SQL providera]
      G --> K[(Jednorazowa baza: PostgreSQL, MySQL, SQL Server)]:::add
      K --> J[Wynik JSON: blokada, skan, przepisanie]:::add
    end
    O --> R[Reguły narzędzia]:::chg
    J --> P{Reguła zgodna z pomiarem?}:::add
    R --> P
    P -->|tak| M[docs/evidence/lock-matrix.md]:::add
    P -->|nie| X[Czerwony test: poprawić regułę]:::add
    J -->|brak pomiaru| N[Wiersz „not measured”, najwyżej Warning]:::add
    subgraph Korpus
      H[Manifest: repo i SHA]:::add --> F1[Kontener: pobranie, sieć bez sekretów]:::add
      F1 --> F2[Kontener: build i analiza, bez sieci]:::add
      F2 -->|nie buduje się| Z[Powód w manifeście, projekt z rezerwy]:::add
      F2 --> D[JSON jako dane niezaufane]:::add
      D --> V[Werdykty na kształt operacji]:::add
      V --> C[docs/evidence/corpus-report.md]:::add
    end
    M --> S[Test poziomów Error i Warning]:::add
    C --> S
    M -. prawda o blokadach .-> V
    S --> R
    classDef add fill:#d7f5dd,stroke:#2e7d32,color:#000
    classDef chg fill:#fff3cd,stroke:#b8860b,color:#000
```

Legenda: zielone — nowe, żółte — zmienione, bez koloru — bez zmian. Plan niczego nie usuwa.

## Etapy

Każdy etap to osobny PR. „0.6.0-e1” i „0.6.0-e2” to etapy planu `release-0-6-0`.

**Wydanie 0.7.0**
- e1: laboratorium dla PostgreSQL i MySQL, macierz, test zgodności, workflow, ADR-006 — pliki: `tests/MigrationGuard.LockLab/`, `tests/MigrationGuard.Evidence.Tests/`, `docs/evidence/`, `.github/workflows/lock-lab.yml`, `docs/adr/`, `docs/SPEC.md`, `MigrationGuard.sln`, `src/MigrationGuard.Tool/MigrationGuard.Tool.csproj` — zależy od: 0.6.0-e2
- e2: poprawki reguł z decyzji 4 poza podziałem na transakcje — pliki: `src/MigrationGuard.Core/Rules/`, `Providers/`, `docs/rules/`, `docs/evidence/`, `tests/` — zależy od: e1
- e3: zakres transakcji i rady MC0004, MC0006, MC0012 — pliki: `src/MigrationGuard.Core/`, `src/MigrationGuard.Tool/ToolRunner.cs`, `docs/rules/`, `docs/evidence/`, `docs/SPEC.md`, `tests/` — zależy od: e2
- e4: providery MySQL — pliki: `docs/evidence/`, `src/MigrationGuard.Core/`, `src/MigrationGuard.Testing/`, `src/MigrationGuard.Tool/`, `tests/`, `MigrationGuard.sln` — zależy od: e3
- e5: laboratorium SQL Server i poprawki reguł SQL Server z decyzji 4 — pliki: `tests/MigrationGuard.LockLab/`, `docs/evidence/`, `.github/workflows/lock-lab.yml`, `src/MigrationGuard.Core/`, `docs/rules/`, `tests/` — zależy od: e4
- e6: edycja SQL Server — pliki: `docs/evidence/`, `src/MigrationGuard.Core/`, `docs/rules/`, `docs/SPEC.md`, `tests/` — zależy od: e5
- e7: README, strony reguł z odnośnikiem do macierzy, wydanie 0.7.0 — pliki: `README.md`, `docs/rules/`, `docs/NOTES.md`, `docs/releases/v0.7.0.md`, `Directory.Build.props` — zależy od: e6

**Wydanie 0.8.0**
- c1: izolacja i wrogi projekt testowy, bez obcego kodu — pliki: `corpus/run/`, `corpus/hostile/`, `.github/workflows/corpus.yml` — zależy od: brak. Weryfikuje się na własnym PR
- c2: manifest, runner i pierwsze przebiegi na prawdziwych projektach — pliki: `corpus/manifest.json`, `corpus/README.md`, `corpus/run/`, `tools/MigrationGuard.Corpus/`, `.github/workflows/corpus.yml` — zależy od: c1 na `master` (GitHub uruchamia ręcznie tylko workflow znany gałęzi domyślnej), e1, 0.6.0-e2. Zgoda właściciela na uruchamianie obcego kodu jest udzielona, tylko dla GitHub Actions
- c3: werdykty i raport — pliki: `corpus/verdicts/`, `docs/evidence/`, `MigrationGuard.sln` — zależy od: c2, e7
- c4: test poziomów, korekty reguł i poziomów — pliki: `src/MigrationGuard.Core/`, `docs/rules/`, `docs/adr/`, `docs/evidence/`, `corpus/verdicts/`, `tests/` — zależy od: c3
- c5: README i wydanie 0.8.0 — pliki: `README.md`, `docs/NOTES.md`, `docs/releases/v0.8.0.md`, `Directory.Build.props` — zależy od: c4

Etapy e1–e7 idą po kolei, bo zmieniają te same profile i reguły. c1 może ruszyć od razu, a c2 równolegle z e2–e7: mają własne pliki i nie dodają runnera do `MigrationGuard.sln`; robi to c3.

**Co zależy od wydania 0.6.0**

| Etap | Potrzebuje | Po co |
|---|---|---|
| e1 | 0.6.0-e1, 0.6.0-e2 | przypadki indeksu współbieżnego i online, w których MC0003 i MC0018 mają milczeć; wspólny `docs/SPEC.md` |
| e2 | 0.6.0-e1 | nowe teksty i warunki MC0003 i MC0018 |
| e3, e4 | 0.6.0-e1, 0.6.0-e2 | odczyt wersji paczki z referencji zestawu, nowy sposób czytania `Up` |
| c2, c3 | 0.6.0-e1, 0.6.0-e2 | migracje bez `Down` nie przerywają analizy; liczniki pokrycia; plik i linia do odnośników |
| e7 | wydanie 0.6.0 | kolejność numerów, polityka wersji, `docs/releases/` |

Kroki właściciela:
1. Plan na `master` przed startem etapów.
2. Zrobione 2026-12-22: akceptacja licencji SQL Server dla laboratorium, także w GitHub Actions (Developer 2017–2025, Express 2017–2022). Przeczytano tylko warunki dla 2025. Zgodność użycia w CI z licencją to nasz wniosek z jej tekstu, nie porada prawna.
3. Zrobione 2026-12-22: zgoda na budowanie i uruchamianie projektów z listy w opisanej izolacji, tylko w GitHub Actions. Lokalny Docker nie jest nią objęty. Próba lokalna 2026-12-21 została zablokowana przez kontrolę uprawnień sesji i nie była ponawiana.
4. Przejrzenie próbki werdyktów przed c5: 30 losowych kształtów. Bez tego raport zostaje z dopiskiem, że oceniał je tylko model.
5. Merge PR, tagi `v0.7.0` i `v0.8.0`, publikacja szkiców Release.

## Edge cases

**Laboratorium**
- Obraz nie pobiera się albo baza nie wstaje → zadanie czerwone z nazwą obrazu; to nie jest wynik „nie zmierzono” — źródło: decyzja 2.
- Operacja kończy się błędem silnika (zmierzone: domyślne `(uuid())` na MySQL, błąd 1674) → wynik „operacja nie wykonuje się” z numerem błędu, bez porównania z regułą — źródło: pomiar.
- Nowa poprawka serwera bez zmiany zachowania → zadanie zielone — źródło: decyzja 2.
- Nowa główna wersja silnika → dopisanie obrazu i osobny PR; reguły o niej nic nie twierdzą, dopóki nie ma pomiaru — źródło: decyzja 1.
- Wersje jednego silnika dają różne wyniki → macierz pokazuje je osobno, a reguła zależy od wersji profilu — źródło: istniejący wzorzec `PostgreSqlProfile.Version`.
- Użytkownik ma wersję bez wsparcia, np. PostgreSQL 14 → reguły działają jak dziś na podstawie dokumentacji; macierz mówi, które wersje zmierzono — źródło: pełnomocnictwo.

**Reguły**
- Zmiana typu CLR, gdy migracja nie podaje typu kolumny → MC0005 zgłasza jak dziś, bo nie wiadomo, co powstanie — źródło: decyzja 4.
- Zmiana typu CLR razem z typem kolumny → bez zmian, ocenia profil — źródło: decyzja 4.
- `NOW()` albo ` now( ) ` → jak `now()` — źródło: decyzja 4.
- `now() + interval '1 day'` → poza listą, więc „może przepisać”, mimo że pomiar pokazał brak przepisania — źródło: decyzja 4; wyrażenia złożone wymagałyby parsera.
- MySQL z `providerVersion: 5` → MC0012 milczy — źródło: decyzja 4.
- PostgreSQL 10 i starszy, `now()` → zgłasza jak dziś — źródło: `PostgreSqlProfile.cs:139-140`.
- Ograniczenie, indeks albo zmiana kolumny osobną operacją na tabeli utworzonej w tej samej migracji → reguły blokad milczą. MC0006 zgłasza, gdy tabela nadrzędna istniała wcześniej, bo jej zapis też jest blokowany — źródło: decyzja 4; pomiar.
- `DropIndex` bez nazwy tabeli → MC0018 zgłasza, bo nie wiadomo, której tabeli dotyczy — źródło: pełnomocnictwo.

**Edycja i providery**
- `edition: "standard"` i `provider: "postgresql"` albo brak `provider` → kod 2 z nazwą klucza — źródło: decyzja 5.
- `edition: "enterprise"`, kolumna `nvarchar(max) NOT NULL` ze stałą → MC0011 zgłasza — źródło: lista wyłączonych typów.
- Enterprise, stała i wiersz bliski limitu 8060 bajtów → MC0011 milczy, choć operacja będzie offline: szerokości wiersza nie widać w operacji. Strona reguły o tym mówi — źródło: strona `ALTER TABLE`; pełnomocnictwo.
- Enterprise, wersja starsza niż 2012 → MC0011 zgłasza — źródło: `SqlServerProfile.cs:13`.
- Provider niewykryty, bo projekt trzyma go w innym zestawie → jak dziś, trzeba podać `provider` — źródło: `ProviderDetector.cs`.
- Oracle z EF Core 10 używa jednej transakcji na wszystkie migracje (z odczytu źródeł) → bez wpływu, bo to MySQL — źródło: decyzja 6.

**Transakcje**
- Zestaw bez referencji do EF Core Relational albo o nieznanej wersji → rada ze zdaniem o EF Core 9, MC0007 bez grup — źródło: decyzja 6.
- Zestaw skompilowany z EF Core 9, a wdrażany przez nowszą wersję → narzędzie opiera się na wersji z kompilacji — źródło: decyzja 6; opisane w README.
- W grupie jedna migracja wyciszona przez `[SafeToRun("MC0007", …)]` → wyciszenie dotyczy tylko jej; jej operacje nadal liczą się do grupy — źródło: pełnomocnictwo.

**Korpus**
- Repozytorium znika albo SHA jest niedostępne → wpis w manifeście „niedostępny”, projekt z rezerwy; kopii nie robimy — źródło: decyzja 3.
- Obcy build potrzebuje sieci w fazie bez sieci → projekt nie wchodzi, powód w manifeście; izolacji nie luzujemy — źródło: decyzja 3.
- Przekroczony limit czasu, pamięci albo rozmiaru wyniku → jak nieudany build — źródło: decyzja 3.
- Migracja, której nie da się odczytać → liczona osobno i widoczna w raporcie, nie pomijana — źródło: ADR-002.
- Kształt bez werdyktu po zmianie reguły → generowanie raportu kończy się błędem i listą braków — źródło: pełnomocnictwo.

## Przykłady

- `AlterColumn<MyEnum>` z `int`, `integer` → `integer`, PostgreSQL 16 → brak MC0005 (dziś Error; pomiar: bez skanu i przepisania)
- int → bigint, PostgreSQL 15–19 i MySQL 8.4, 9.7 → `MC0005 error`, „potwierdzone” (pomiar)
- `timestamp with time zone` → `timestamp without time zone`, PostgreSQL → `MC0005 warning` z warunkiem UTC (pomiar)
- `AddColumn(nullable: false, defaultValueSql: "now()")` na dużej tabeli, PostgreSQL 16 → brak MC0011 (dziś Warning; pomiar)
- To samo z `gen_random_uuid()` → `MC0011 warning` „przepisuje” (pomiar)
- To samo z `my_func()` → `MC0011 warning` „może przepisać” (decyzja 4)
- `AddCheckConstraint` na istniejącej tabeli, MySQL 8.4 → `MC0012 error` (dziś nic; pomiar: kopia tabeli, zapis zablokowany)
- `DropIndex` na PostgreSQL → `MC0018 warning` (dziś Error; pomiar: bez skanu)
- `AddForeignKey`, zestaw z EF Core 9.0.4 → rada z „następna migracja” i `suppressTransaction: true`; z EF Core 10 → rada bez zdania o EF Core 9 (pomiar zakresu transakcji)
- EF Core 9, nowe migracje `A` (AlterColumn), `B` (CreateTable, potem `Sql(…, suppressTransaction: true)`, potem AlterColumn), `C` (UPDATE), z `--baseline-ref` → `A` i początek `B` to jedna grupa, reszta `B` ma własną transakcję, `C` zaczyna nową, więc MC0007 na `C` nie wymienia nikogo (pomiar zakresu)
- EF Core 9, `--baseline-ref origin/main`, nowe migracje `A` (AlterColumn) i `B` (UPDATE) → MC0007 na `B` wymienia `A`; na EF Core 10 komunikat jak dziś (decyzja 6)
- `{"provider":"sqlserver","providerVersion":2022,"edition":"standard"}` i indeks z `SqlServer:Online=true` → MC0003 „migracja się nie wykona”, błąd 1712 (pomiar)
- Ta sama konfiguracja z `"edition":"enterprise"` i `AddColumn<int>(nullable: false, defaultValue: 0)` na dużej tabeli → brak MC0011 (pomiar)
- `AlterColumn<long>` z `int`, SQL Server 2022 → `MC0005 error` (dziś nic; pomiar: przepisanie pod Sch-M)
- `nvarchar(50)` → `nvarchar(100)`, SQL Server → brak MC0005 (pomiar)
- Zestaw z referencją `MySql.EntityFrameworkCore`, bez konfiguracji → wykryty MySQL; dodanie kolumny z `MySQL:ValueGenerationStrategy = IdentityColumn` → `MC0014 error` (dziś provider niewykryty)
- 24 niezależne znaleziska w 4 projektach, 2 fałszywe, 1 niepewne → 12,5%, reguła nie może mieć Warning i spada do Info (decyzja 1)
- 12 znalezisk w 2 projektach, 0 fałszywych → „mała próba”, poziom według laboratorium (decyzja 1)

## Opcje architektoniczne

Drivery: twierdzenie reguły da się odtworzyć jednym poleceniem; zwykłe `dotnet test` działa bez Dockera; obcy kod nie ma dostępu do sekretów ani do repozytorium.

**Dowód o silniku**

| Wariant | Koszt i ryzyko |
|---|---|
| Bez zmiany: tylko dokumentacja | Zerowy koszt. Pomiar znalazł dwa fałszywe alarmy, jedno pominięte ryzyko i trzy nieskuteczne rady, których dokumentacja nie wykryła |
| A. Program laboratorium, wyniki w repo, test zgodności bez Dockera (wybrany) | Średni. Wyniki mogą się zestarzeć; pilnuje tego cotygodniowy workflow |
| B. Testy integracyjne z bazą w głównym zestawie testów | Mniejszy, ale każdy współtwórca potrzebuje Dockera, a publicznej macierzy nie ma |

**Uruchamianie korpusu**

| Wariant | Koszt i ryzyko |
|---|---|
| Bez zmiany: brak korpusu | Poziomy reguł zostają opinią |
| A. Kontener w dwóch fazach, na maszynie GitHuba (wybrany) | Średni. Część projektów może się nie zbudować bez sieci |
| B. Analiza tekstu plików migracji, bez budowania | Najbezpieczniejszy, ale wymaga Roslyn i nie mierzy produktu, który czyta operacje (ADR-001) |
| C. Budowanie bezpośrednio na maszynie | Najtańszy; obcy kod ma dostęp do plików i poświadczeń. Odrzucony |

ADR-006 zapisuje zasadę poziomów i oba wybory. Koszt odwrócenia jest mały: laboratorium i korpus nie wchodzą do paczek.

## Poza zakresem

- Parsowanie SQL w rdzeniu — `docs/SPEC.md` §8. Korpus mierzy, ile migracji to dotyczy; wynik jest wejściem do późniejszej decyzji.
- Połączenie narzędzia z bazą użytkownika i wykonywanie migracji — `docs/SPEC.md` §8.
- MariaDB, SQLite, Oracle Database — brak profili i pomiaru.
- Azure SQL Database i Managed Instance jako osobne edycje — laboratorium ich nie zmierzy, a dokumentacja nie potwierdza wszystkich zachowań. Bez `edition` użytkownik Azure widzi dzisiejsze teksty.
- Publikacja czasów i rankingów — decyzja 2.
- Kontekst poprzedniego wydania aplikacji dla MC0001 i MC0002 — późniejszy etap rozwoju.
- Nowe reguły dla PostgreSQL i MySQL poza poprawkami z pomiaru — najpierw dowód dla istniejących.
- Klucz obcy zadeklarowany wewnątrz `CREATE TABLE`, który blokuje istniejącą tabelę nadrzędną — kandydat na rozszerzenie MC0006; macierz pokazuje go od e1 jako pominięte ryzyko, a decyzję podejmuje c4 z liczbą wystąpień w korpusie.

## Weryfikacja

- Każdy etap: `dotnet build MigrationGuard.sln -c Release` bez ostrzeżeń i `dotnet test MigrationGuard.sln -c Release` zielone, z liczbą przebiegów, na maszynie bez Dockera. `dotnet pack` daje dokładnie cztery paczki. Po zmianie reguł macierz jest wygenerowana ponownie.
- e1:
  1. najpierw porównanie SQL z EF Core 8 i 11 dla wszystkich przypadków; wynik do Run log;
  2. program laboratorium lokalnie na wszystkich obrazach odtwarza tabelę ze „Stanu obecnego”; każda różnica jest wyjaśniona przed merge;
  3. ręczna zmiana jednego wyniku w JSON daje czerwony test i czerwony workflow;
  4. workflow jest zielony na PR, a czas każdego zadania zapisany w Run log.
- e2: rozbieżności MC0005, MC0011, MC0012 i MC0018 znikają z listy znanych rozbieżności; pozostałe wiersze macierzy bez zmian.
- e3: rada wykonana jako dwie prawdziwe migracje na PostgreSQL przez `Migrate()` na EF Core 8, 9, 10 i 11; w czasie `VALIDATE` w `pg_locks` nie ma silniejszej blokady niż SHARE UPDATE EXCLUSIVE.
- e4: CLI i `MigrationCheck` na fixture'ach trzech paczek; SQL generatora Oracle porównany z Pomelo dla przypadków MySQL, a różny zmierzony. `ActiveProvider` widziany w migracji równy temu, który podaje sam provider, także dla Microting 10.0.5 i 10.0.6.
- e5: program laboratorium odtwarza tabelę SQL Server ze „Stanu obecnego” na czterech wersjach i obu rodzajach edycji; każda różnica jest wyjaśniona przed merge. Najpierw sprawdzić, czy int→bigint z `ONLINE = ON` działa na Enterprise, bo próba online objęła tylko NOT NULL, a rada MC0005 od tego zależy. Metoda: otwarta transakcja, `sys.dm_tran_locks`, bajty dziennika i odczyty stron na dwóch rozmiarach. Operacje online sprawdza druga sesja w trakcie działania, bo po zakończeniu widać tylko blokadę końcową. Domierzone: `varchar(n)`, `varbinary(n)`.
- e6: każdy wiersz tabeli edycji przez plik konfiguracji i przez `DbProvider` i zgodność z macierzą.
- e7, c5: paczka zainstalowana lokalnie i uruchomiona na fixture'ach; odnośniki README do `docs/evidence/` działają.
- c1: własny, celowo wrogi projekt testowy, którego build próbuje odczytać zmienne środowiska, zapisać poza swoim katalogiem, połączyć się z siecią w fazie bez sieci, w fazie pobrania sięgnąć poza listę dozwolonych nazw, w tym do adresu metadanych i sieci prywatnej, oraz przekroczyć limity pamięci, procesów, dysku i czasu. Każda próba musi się nie udać, a zwykły projekt testowy z paczką z nuget.org musi się zbudować.
- c2: najpierw jeden mały projekt, potem reszta. Lista: przeanalizowane, niezbudowane z powodem.
- c3: drugi przebieg na tych samych SHA daje identyczny raport; liczby w raporcie przeliczone niezależnie z JSON.
- c4: ręczne podniesienie poziomu jednej reguły ponad dozwolony daje czerwony test.

## Ryzyka

- Większość projektów może się nie zbudować w izolacji → 4 projekty rezerwowe. Jeżeli mimo to zostanie mniej niż 10, c2 kończy się zapisem przyczyn i zgłoszeniem do właściciela; wydanie 0.8.0 czeka.
- Restore wykonuje obcy kod z dostępem do sieci → w kontenerze nie ma nic do wykradzenia; maszyna GitHuba jest jednorazowa. Kontener nie jest pełną granicą bezpieczeństwa, więc jedyne dozwolone miejsce to GitHub Actions, nie laptop.
- Werdykty modelu mogą być błędne w ten sam sposób → prawda o blokadach z laboratorium, niepewne liczone jak fałszywe, próbka dla właściciela.
- Korpus ma głównie EF Core 10 i niewiele małych aplikacji → raport podaje rozkład wersji i nie uogólnia.
- Wyniki są z małych tabel bez obciążenia → macierz mówi o rodzaju blokady i o tym, czy praca rośnie z tabelą, a nie o czasie w produkcji.
- Proxy z listą nazw i sieć `internal` nie były sprawdzone, a restore może potrzebować dodatkowego adresu → rozstrzyga c1; każdy nowy adres jest wpisany w manifeście i widoczny w PR.
- Licencje sprzed 2025 nie były przeczytane, a wyniki dla edycji Standard 2017–2022 pochodzą z Express → macierz podaje dokładną edycję pomiaru.
- Start SQL Server trwał w próbie około minuty, a przy obciążonej maszynie dłużej → jeden kontener na wersję i edycję dla wszystkich przypadków, czekanie na udane logowanie zamiast stałego czasu.
- MC0005, MC0013, MC0014 i MC0015 jako Error na SQL Server przerwą część buildów → zapis w nocie; działają `[SafeToRun]` i `severity`.
- Pobieranie obrazów może trafić na limit Docker Hub → osobne zadania na silnik, ponowienie, a czerwony cotygodniowy przebieg nie blokuje PR.
- MC0012 jako Error na MySQL przerwie część buildów → zapis w nocie; `[SafeToRun]` i `severity` działają jak dla innych reguł.
- Obniżenie MC0018 może ukryć długie oczekiwanie na blokadę → tekst reguły mówi o kolejce i `lock_timeout`; poziom da się podnieść w konfiguracji.
- Wersja EF Core z kompilacji może różnić się od wersji przy wdrożeniu → README; przy nieznanej wersji rada jest ostrożniejsza.
- Plan 0.6.0 jest w trakcie realizacji → przed e1 sprawdzić, czy nazwy `ProviderPackageVersion`, `OperationCount` i `UnanalyzedSqlCount` zostały bez zmian.

## Run log

- 2026-12-21: plan napisany przez /spec w podsesji orkiestratora na `master` `f60cd53`. Pytań do właściciela nie było: rozstrzyga pełnomocnictwo z 2026-12-21. Pomiary wykonane na PostgreSQL 15–19 i MySQL 8.4 i 9.7, zakres transakcji na EF Core 8, 9, 10 i 11, nazwy providerów MySQL na uruchomieniu.
- 2026-12-21: nie sprawdzono: SQL Server (licencja), budowania projektów korpusu (próba zablokowana przez kontrolę uprawnień), udziału surowego SQL liczonego operacjami, odsetka fałszywych alarmów, laboratorium na Npgsql EF 11 i Microting, dodania AUTO_INCREMENT operacją EF, działania obu workflow w GitHub Actions.
- 2026-12-22: `claims-checker` sprawdził 25 twierdzeń: 22 potwierdzone. Poprawione: zakres odsetka surowego SQL, licencje rezerwy, opis próby ze zmianą typu CLR i milczenie MC0014 dla Oracle oznaczone jako wniosek.
- 2026-12-22: recenzja `plan-reviewer`, 26 uwag, wszystkie rozstrzygnięte. Najważniejsze zmiany: c1 podzielony na izolację i projekty, sieć przez proxy z listą nazw, wspólny warunek nowej tabeli dla wszystkich reguł blokad, osobna lista stałych T-SQL, kontrakt grup transakcji, Azure poza zakresem, SQL Server 2017 w laboratorium, Piranha na liście podstawowej.
- 2026-12-22: po recenzji domierzone na PostgreSQL 15–19: rady MC0004, MC0006, MC0012 i MC0015, klucz obcy wewnątrz `CREATE TABLE`, timestamptz↔timestamp przy strefie UTC i `Europe/Warsaw`, 18 wyrażeń domyślnych.
- 2026-12-22: przepływ jest w tym pliku jako Mermaid zamiast osobnej strony; składni diagramu nie sprawdzono narzędziem. Właściciel nie oglądał planu: sesja `/spec` uznała go za gotowy na podstawie ogólnego pełnomocnictwa.
- 2026-12-22: licencje SQL Server zaakceptowane przez użytkownika w sesji `/spec`. Zmierzone 2017, 2019, 2022 i 2025 w dwóch edycjach każda. Skutek: cztery reguły, które na SQL Server milczą, dostają poziom Error w e5, lista stałych T-SQL jest potwierdzona, a rady MC0003, MC0006 i MC0012 dla SQL Server są poprawione. Te zmiany powstały po recenzji `plan-reviewer`.
- 2026-12-22: `claims-checker` sprawdził 17 twierdzeń o SQL Server względem surowych wyników: 15 potwierdzonych. Poprawione dwa zbyt szerokie: o zapisie w trakcie operacji online i o identycznych wynikach wszystkich wersji.
- 2026-12-22: właściciel zgodził się na budowanie obcych projektów w izolacji, tylko w GitHub Actions. Etap c2 nie czeka już na zgodę, a jedynie na c1 na `master`, e1 i 0.6.0-e2.
