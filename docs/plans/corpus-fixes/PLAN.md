# Poprawki narzędzia znalezione na korpusie publicznych projektów
Zadanie: naprawić pięć błędów zauważonych w etapie c2 planu `evidence` (przebieg 13 publicznych projektów, 20 kontekstów, 1818 migracji; opis i odnośniki w `docs/plans/evidence/run-log-c2.md`, PR 16) · Zadanie finansowe: nie

Skrót źródła „pełnomocnictwo” znaczy to samo co w planie `release-0-6-0`: właściciel pozwolił rozstrzygać decyzje samodzielnie na korzyść jakości, a przed 1.0 zgodność wstecz nie jest ograniczeniem.

## Stan obecny
- Narzędzie działa na samym `Microsoft.NETCore.App` — `src/MigrationGuard.Tool/MigrationGuard.Tool.csproj`. Zestaw, w którym choć jeden typ potrzebuje ASP.NET Core, kończy analizę kodem 2. Podpowiedź każe dołożyć paczki obok zestawu, a tych zestawów nie ma w paczkach — `src/MigrationGuard.Tool/ToolRunner.cs`, `DescribeMissingDependency`. Korpus: 6 z 20 kontekstów, 4 z 13 projektów.
- Zestawy wspólnego frameworka dostaje się przez host .NET: proces uruchomiony z `runtimeconfig.json`, który wymienia oba frameworki, odczytał wszystkie 6 kontekstów. Ręczne dokładanie plików zostawiało starsze wersje zestawów, które ma i narzędzie, i framework — `docs/plans/evidence/run-log-c2.md`.
- `Down`, który rzuca wyjątek inny niż `NotSupportedException` i `NotImplementedException`, przerywa odczyt całej migracji — `src/MigrationGuard.Core/MigrationLoader.cs`, `ReadDownOperations`. Korpus: wszystkie 14 nieodczytanych migracji, `Exception` i `InvalidOperationException` z tekstem, że migracji nie da się cofnąć.
- `Exception.TargetSite` wskazuje klasę migracji, gdy wyjątek rzuca ona sama, a typ z BCL, gdy np. `File.ReadAllText` nie znajduje pliku. Zmierzone na EF Core 8 i 11.
- MC0005 porównuje nazwy typów kolumny, także gdy jednej brakuje — `src/MigrationGuard.Core/Rules/AlterColumnTypeRule.cs`, `IsTypeChange`. EF Core 3 pisał `oldType` bez `type`. Korpus: 12 takich zgłoszeń Error na PostgreSQL i 1 na MySQL; dwa opisują prawdziwe przepisanie tabeli (`text` → `maxLength: 250`, `character varying(20)` → `maxLength: 10`), pozostałe 11 to zmiana NOT NULL, wartości domyślnej albo wydłużenie.
- Typ, którego migracja nie podaje, wybiera dostawca z typu CLR, długości, precyzji i skali. Zmierzone generatorem SQL dostawców (Npgsql 8.0.11 i 11.0.0, Pomelo 8.0.2, Oracle 8.0.14): Npgsql daje w obu wersjach te same typy, a Pomelo i Oracle różnią się dla `decimal` bez pełnej precyzji, `DateTimeOffset`, `TimeOnly` i wersji wiersza. `IsUnicode = false` niczego nie zmienia.
- MC0009 zgłasza każdą migrację z `UPDATE` w `Up` i usuwaniem czegokolwiek w `Down` — `src/MigrationGuard.Core/Rules/IrreversibleDownRule.cs`. Korpus ma migrację, która uzupełnia jedną tabelę, a w `Down` usuwa inną, nową.
- MC0002 przy przeniesieniu tabeli do innego schematu pisze `Renames table "X" to "X"` — `src/MigrationGuard.Core/Rules/RenameRule.cs`.

## Decyzje
**1. ASP.NET Core**
- Gdy zestaw potrzebuje ASP.NET Core, a jego środowisko jest zainstalowane, narzędzie uruchamia się ponownie z oboma frameworkami i daje ten sam wynik, wyjście i kod, jaki dałby zwykły zestaw — źródło: zadanie („kończy analizę kodem 2”); pomiar c2.
- Narzędzie nie wymaga ASP.NET Core na stałe, bo wtedy przestałoby działać na obrazach z samym środowiskiem .NET — źródło: zadanie („twarda zależność mogłaby zepsuć narzędzie”).
- Gdy ASP.NET Core nie jest zainstalowane, analiza kończy się kodem 2 jak dziś, a analiza idzie w bieżącym procesie, więc zestaw, który ASP.NET Core tylko wymienia, dalej przechodzi. Podpowiedź powstaje, jak dziś, z rzeczywistego błędu: gdy brakuje `Microsoft.AspNetCore.*` albo `Microsoft.Extensions.*`, wymienia obie możliwe przyczyny, czyli ASP.NET Core Runtime w wersji pasującej do zestawu i paczkę NuGet — źródło: zadanie („rada w komunikacie nie pomaga”); ADR-002, nieprzeczytana migracja nigdy nie jest zielona.
- O potrzebie decyduje sprawdzenie odwołań zestawu i zestawów leżących obok niego, bez ładowania ich. Zestaw „potrzebuje”, gdy jakiegoś odwołania nie ma obok, narzędzie go nie ma albo ma je w starszej wersji, a ma je najnowsza zainstalowana wersja ASP.NET Core — źródło: wybór planu — jedno uruchomienie bez zgadywania po treści błędu; nadmiarowe „tak” kosztuje tylko start drugiego procesu.
- Ponowne uruchomienie jest w programie narzędzia, a nie w `ToolRunner`, więc testy i runner korpusu dalej wołają analizę w swoim procesie — źródło: wybór planu — istniejący podział `Program` i `ToolRunner`.

- Gdy drugi proces nie wystartuje, analiza idzie w bieżącym procesie. Każdy jego kod inny niż 0 i 1 to kod 2 — źródło: `docs/SPEC.md` §4.
- Plik, którego nie da się odczytać jako zestawu, sprawdzenie odwołań pomija, a zły albo brakujący zestaw wejściowy zgłasza `ToolRunner` jak dziś — źródło: `docs/SPEC.md` §4.

**2. `Down`, który rzuca wyjątek**
- `NotSupportedException` i `NotImplementedException` działają jak dziś, bez względu na to, kto je rzucił; to one obsługują migrację bez `Down` — źródło: plan `release-0-6-0`, decyzja 2.
- Każdy inny wyjątek rzucony przez kod z zestawu migracji znaczy to samo: migracji nie da się cofnąć, lista operacji `Down` jest pusta, `Up` jest analizowane — źródło: zadanie; na takiej migracji cofnięcie kończy się wyjątkiem i niczego nie niszczy.
- Wyjątek, który powstał poza kodem migracji (brak pliku, błąd biblioteki), wychodzi jak dziś i daje kod 2. Tak samo, i przed sprawdzeniem pochodzenia, `TypeLoadException`, `MissingMemberException`, `IOException`, `BadImageFormatException` i `TypeInitializationException` z typami pochodnymi: tak środowisko .NET zgłasza brak zestawu, typu albo metody — źródło: ADR-002. To zmienia decyzję 2 planu `release-0-6-0`, która przepuszczała tylko dwa typy wyjątków.
- Wyjątki z `Up` bez zmian — źródło: ADR-002.

**3. MC0005 bez podanego typu**
- Typ, którego migracja nie podaje, reguła bierze od profilu dostawcy, osobno dla strony starej i nowej, i dopiero wtedy porównuje. Dotyczy to PostgreSQL i MySQL i tylko kolumn z tabeli niżej, dla których wszystkie zmierzone wersje dostawców dają jedną odpowiedź — źródło: zadanie; pomiar generatorów.

| Typ CLR | PostgreSQL | MySQL |
|---|---|---|
| `bool` | `boolean` | `tinyint(1)` |
| `short`, `int`, `long` | `smallint`, `integer`, `bigint` | `smallint`, `int`, `bigint` |
| `float`, `double` | `real`, `double precision` | `float`, `double` |
| `decimal` | `numeric`, `numeric(p)`, `numeric(p,s)` | `decimal(p,s)`, gdy podane są obie liczby |
| `Guid` | `uuid` | `char(36)` |
| `string` | `text`, `character varying(n)` | `varchar(n)` dla n ≤ 4000; bez długości nieustalony, bo kolumna w kluczu lub indeksie to `varchar(255)`, a inna `longtext` |
| `byte[]` | `bytea` | `varbinary(n)` dla n ≤ 4000; bez długości nieustalony |
| `DateOnly`, `TimeSpan` | `date`, `interval` | `date`, `time(6)` |
| `DateTimeOffset` | `timestamp with time zone` | nieustalony |
| `DateTime` | nieustalony: zależy od wersji Npgsql i przełącznika zgodności | `datetime(6)` |
| inny typ, stała długość, wersja wiersza, precyzja daty lub czasu | nieustalony | nieustalony |

- Test w repo porównuje tę tabelę z generatorami wszystkich pięciu dostawców, których używają testy. Osobnych przypadków laboratorium nie ma, bo reguła nie dostaje nowego faktu o blokadach: porównuje typy, które laboratorium już zmierzyło — źródło: `docs/SPEC.md`, „Rule facts policy”.
- Gdy na MySQL podany typ ma dopisany zestaw znaków albo porównywanie, a drugi jest z tabeli, nie wiadomo, czy zestaw znaków się zmienia, więc wynik to Warning — źródło: pełnomocnictwo.
- Gdy typu nie da się ustalić, a typ CLR się zmienił, poziom wybiera jak dziś profil, czyli Error na PostgreSQL i MySQL — źródło: plan `evidence`, Edge cases. Na SQL Server e5b wybierze tak Warning.
- Gdy nie da się ustalić dokładnie jednej strony, a typ CLR się nie zmienił, reguła zgłasza Warning z własnym zdaniem, że migracja nie podaje typu. Zdanie o strefie czasowej z PostgreSQL tu nie pasuje — źródło: plan `evidence`, decyzja 4 (brak typu na SQL Server daje Warning); decyzja 1 tamtego planu nie pozwala na Error bez pewności.
- Gdy obu stron nie da się ustalić, a typ CLR się nie zmienił, reguła milczy jak dziś — źródło: wybór planu — nic nie wskazuje na zmianę.
- Reguła zacznie zgłaszać zmiany, których dziś nie widzi, bo migracja nie podaje żadnego typu, np. `maxLength` 100 → 50, a na MySQL także 50 → 100, które przekracza granicę 255 bajtów — źródło: strona MC0005; pełnomocnictwo.

**4. MC0009**
- Reguła zgłasza tylko wtedy, gdy `Down` usuwa to, co `Up` uzupełnił: tę samą tabelę, wiersze tej tabeli albo uzupełnianą kolumnę — źródło: strona MC0009 („`Up` backfills data into that column and `Down` drops it”).
- Dla surowego SQL po jednej stronie wystarcza, że tekst zawiera nazwę tabeli, a przy usuwaniu kolumny także nazwę kolumny, jako całe słowa. To rozszerza zasadę z `docs/SPEC.md` §8, że reguły patrzą tylko na początek polecenia, dalej bez parsowania — źródło: pełnomocnictwo.
- Dwa różne podane schematy to różne tabele. Brak schematu po jednej stronie pasuje do każdego — źródło: pełnomocnictwo.
- Gdy obie strony to surowy SQL albo migracja zmienia nazwę tabeli lub kolumny, reguła zgłasza jak dziś, bo nie da się tego powiązać po nazwach — źródło: pełnomocnictwo; pominięte ryzyko jest gorsze niż ostrzeżenie do wyciszenia.

**5. MC0002**
- Przeniesienie do innego schematu ma własny tekst z nazwami schematów. Poziom i zakres reguły bez zmian — źródło: zadanie.
- Brak nowego schematu przy nowej nazwie nie jest nazywany przeniesieniem. Zmierzone generatorami: PostgreSQL zostawia wtedy tabelę w jej schemacie, a SQL Server przenosi ją do domyślnego — źródło: pomiar.

**Kolejność z etapem e5b**
- e5b planu `evidence` przebudowuje MC0005 dla SQL Server w tych samych plikach. 2026-12-22 druga sesja jest w e5a i nie zmienia `src/` (sprawdzone w jej worktree). Ten PR wchodzi więc przed e5b, a e5b i e6 zaczynają od `master` po nim. Wspólne pliki: `AlterColumnTypeRule.cs`, `Providers/`, `docs/rules/MC0005.md`. Punkt 3 jest osobnym commitem, żeby dało się go oddzielić — źródło: zadanie („uzgodnij kolejność”).

## Zmiany
- Ponowne uruchomienie z ASP.NET Core i nowa podpowiedź — `src/MigrationGuard.Tool/`, nowy projekt testowy aplikacji web w `tests/`, `MigrationGuard.sln`, `docs/adr/ADR-002-assembly-loading.md`, `README.md`.
- Nieodwracalny `Down` — `src/MigrationGuard.Core/MigrationLoader.cs`, `docs/adr/ADR-002-assembly-loading.md`, `docs/rules/MC0009.md`, `README.md`.
- Typ domyślny dostawcy, nowa wirtualna metoda publicznego `ProviderProfile` — `src/MigrationGuard.Core/Providers/`, `src/MigrationGuard.Core/Rules/AlterColumnTypeRule.cs`, `docs/rules/MC0005.md`, `docs/SPEC.md`; porównanie z generatorami w `tests/MigrationGuard.Testing.Tests/` i `tests/MigrationGuard.Testing.Ef11.Tests/`.
- Powiązanie uzupełnienia z usunięciem — `src/MigrationGuard.Core/Rules/IrreversibleDownRule.cs`, `docs/rules/MC0009.md`, `docs/SPEC.md`, `docs/adr/ADR-001-analysis-layer.md`.
- Tekst przeniesienia do schematu — `src/MigrationGuard.Core/Rules/RenameRule.cs`, `docs/rules/MC0002.md`.

## Edge cases
- Zestaw jest biblioteką, więc nie ma własnego `runtimeconfig.json` → decydują odwołania, a nie ten plik — źródło: korpus, konteksty w bibliotekach.
- Drugi proces ma już ASP.NET Core → nie uruchamia trzeciego — źródło: decyzja 1.
- Nie ma programu `dotnet` w katalogu środowiska (np. publikacja samodzielna) → analiza idzie w bieżącym procesie jak dziś — źródło: decyzja 1.
- Ścieżki i argumenty ze spacjami → trafiają do drugiego procesu bez zmian — źródło: wybór planu — katalogi ze spacjami są zwykłe na Windows.
- `Down` rzuca wyjątek przez metodę pomocniczą albo klasę bazową z tego samego zestawu → migracja nieodwracalna — źródło: decyzja 2.
- `Down` rzuca, bo brakuje zestawu dostawcy → kod 2 — źródło: decyzja 2.
- `Down` rzuca wyjątek z własnego sprawdzenia środowiska, np. braku zmiennej → liczy się jak nieodwracalna; ginie najwyżej ostrzeżenie MC0009 — źródło: decyzja 2, zapisane w ADR.
- `oldType: "jsonb"`, nowy typ niepodany, CLR `string` → zmiana na `text`, Error — źródło: decyzja 3.
- `AlterColumn<DateTime>` z `oldType: "timestamp without time zone"`, nowy typ niepodany, PostgreSQL → Warning; gdy nie ma obu typów → cisza — źródło: decyzja 3.
- `UPDATE` uzupełnia dwie tabele, a `Down` usuwa drugą → zgłoszenie wskazuje drugą operację — źródło: decyzja 4.

## Przykłady
- aplikacja web z migracjami, ASP.NET Core zainstalowane → raport ze znaleziskami, `0 not analyzed`, kod 0 albo 1 (dziś 2)
- ta sama aplikacja bez ASP.NET Core Runtime → kod 2, podpowiedź o ASP.NET Core Runtime
- `Down` z `throw new Exception("Irreversible migration.")`, w `Up` `DropColumn` → `MC0001 error`, migracja odczytana (dziś kod 2)
- `Down` z `File.ReadAllText` brakującego pliku → kod 2 jak dziś
- `AlterColumn<bool>(nullable: false, defaultValue: false, oldClrType: typeof(bool), oldType: "boolean", …)`, PostgreSQL → brak MC0005 (dziś Error)
- `AlterColumn<string>(maxLength: 152, oldType: "character varying(100)", oldMaxLength: 100)`, PostgreSQL → brak MC0005
- `AlterColumn<string>(maxLength: 10, oldType: "character varying(20)", oldMaxLength: 20)`, PostgreSQL → `MC0005 error`
- `AlterColumn<string>(maxLength: 250, oldType: "text")`, PostgreSQL → `MC0005 error`
- `AlterColumn<bool>(…, oldType: "tinyint(1)")`, MySQL → brak MC0005
- `AlterColumn<string>(maxLength: 100, oldType: "varchar(100) CHARACTER SET utf8mb4", oldMaxLength: 100)`, MySQL → `MC0005 warning` (dziś Error)
- `AlterColumn<string>(maxLength: 100, oldMaxLength: 50)` bez typów, MySQL → `MC0005 error`, PostgreSQL → brak
- migracja bez `Down` → odczytana jak dziś
- `UPDATE [Magda].[KboSyncQueue] …` w `Up`, `DropTable("OrganisationTerminationList")` w `Down` → brak MC0009 (dziś Warning)
- `UPDATE "Users" SET "FullName" = …` w `Up`, `DropColumn("FullName", "Users")` w `Down` → `MC0009 warning`
- `RenameTable("SeatTypeList", schema: "OrganisationRegistry", newName: "SeatTypeList", newSchema: "Backoffice")` → `MC0002 error`, tekst mówi o przeniesieniu ze schematu `OrganisationRegistry` do `Backoffice`
- `RenameTable("Orders", newSchema: "Archive")` → `Moves table "Orders" from the default schema to schema "Archive"`
- `RenameTable("Orders", schema: "Sales", newName: "Invoices", newSchema: "Archive")` → `Renames table "Orders" to "Invoices" and moves it from schema "Sales" to schema "Archive"`

## Poza zakresem
- Klasa migracji bez atrybutu `[Migration]` — to, że EF Core jej nie wykona, nie zostało sprawdzone uruchomieniem.
- MC0005 na SQL Server — robi to e5b.
- Usunięcie z runnera korpusu własnego sposobu na ASP.NET Core — runner jest w PR 16; robi to c3 po scaleniu obu. Do tego czasu zostaje też `MigrationGuard.Corpus.WebFixture`, drugi projekt web w repo: należy do testów runnera.
- Nota wydania 0.7.0 i tabela reguł w README — robi to e7.

## Weryfikacja
- `dotnet test MigrationGuard.sln -c Release` na trzech wersjach .NET, `dotnet format --verify-no-changes`.
- Zbudowane narzędzie (wszystkie trzy wersje) uruchomione jako proces na nowym projekcie web.
- Paczka narzędzia zainstalowana lokalnie z `dotnet pack` i uruchomiona na tym samym projekcie: w paczce musi być drugi plik konfiguracji.
- Ta sama paczka w obrazie `dotnet/runtime`, bez ASP.NET Core: zwykły zestaw daje wynik jak dziś, a projekt web kod 2 z nową podpowiedzią. To nasz własny kod, więc Docker na maszynie dewelopera jest dozwolony.
- Po scaleniu tego PR i PR 16: przebieg `corpus.yml` z `master`; oczekiwane 0 nieodczytanych migracji.

## Ryzyka
- Drugi proces wydłuża start → tylko dla zestawów, które dziś kończą się błędem.
- Nowe znaleziska MC0005 dla zmian, których migracja nie nazywa → zapis w Run log dla noty 0.7.0; działają `[SafeToRun]` i `severity`.
- MC0009 milczy, gdy powiązanie widać tylko w kodzie, którego reguła nie zna → strona reguły to mówi.

## Run log
- 2026-12-22: plan napisany na `master` `7b9f557`, branch `fix/corpus-findings`. Bez pytań do właściciela, zgodnie z pełnomocnictwem. Wizualizacji nie ma: jedyny przepływ to ponowne uruchomienie narzędzia.
- 2026-12-22: `plan-reviewer`: 18 uwag, wszystkie naniesione. Najważniejsze: zachowanie bez ASP.NET Core i jego sprawdzenie w obrazie z samym środowiskiem .NET, zamknięta lista błędów ładowania, tabela typów domyślnych z testem w repo, zestaw znaków na MySQL, schemat w MC0009.
- 2026-12-22: drugi proces dostaje `--roll-forward LatestMajor` w wierszu poleceń i jeden wspólny plik konfiguracji. Pierwsza wersja, z plikiem na każdą wersję .NET i ustawieniem w pliku, nie startowała przy .NET 11 i ASP.NET Core 8: host szukał ASP.NET Core 11 albo .NET 8 (sprawdzone na osobnym katalogu .NET).
- 2026-12-22: test tabeli typów domyślnych wykrył, że precyzja daty lub czasu zmienia typ (`timestamp(3) with time zone`), więc takie kolumny są nieustalone.
- 2026-12-22: test odczytu zestawów wykrył, że host .NET 8 i 10 wymienia `System.Private.CoreLib` dwa razy; bez poprawki narzędzie na tych środowiskach kończyłoby się wyjątkiem.
- 2026-12-22: `code-review` (high): 6 uwag, wszystkie poprawione. Trzy dotyczyły zachowania: uszkodzony `deps.json` dawał kod 1 zamiast 2, MC0009 gubiło zmianę nazwy zapisaną surowym SQL-em, a tekst bez długości na MySQL w kluczu lub indeksie to `varchar(255)`, nie `longtext`. `security-review`: bez podatności.
- 2026-12-22: `simplify`: uproszczone warunki MC0005 i tabele typów, usunięte zdublowane ścieżki w testach. Zachowanie bez zmian.
- 2026-12-22: weryfikacja: 1140 testów, 0 pominiętych, budowanie bez ostrzeżeń. Paczka w obrazach `runtime` 8.0 i 10.0 oraz `aspnet` 8.0 i 10.0: zwykły zestaw daje wszędzie ten sam wynik, projekt web kod 1 ze znaleziskiem na `aspnet` i kod 2 z podpowiedzią na `runtime`.
- 2026-12-22: przebieg korpusu na połączonych gałęziach odłożony do scalenia obu PR, bo wymagałby dodatkowej gałęzi w publicznym repo. Do tego czasu 0 nieodczytanych migracji i mniej fałszywych MC0005 to wniosek z testów, nie pomiar na projektach.
- Do opisu wydania 0.7.0: MC0005 zgłasza zmiany bez podanego typu, których wcześniej nie widziała, np. skrócenie `maxLength`; MC0009 milczy, gdy `Down` usuwa coś innego; zestaw z ASP.NET Core jest analizowany; `Down` z dowolnym własnym wyjątkiem nie kończy analizy.
- Dla e5b: `ColumnTypeChangeRewrites` dostaje `null` tylko wtedy, gdy typu nie zna ani migracja, ani `DefaultColumnType`, a typ CLR się zmienia. Gdy nieznane są oba typy i typ CLR jest ten sam, reguła milczy, a plan `evidence` chce wtedy na SQL Server Warning.
