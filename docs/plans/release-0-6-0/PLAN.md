# Wydanie 0.6.0: zaufanie od pierwszego uruchomienia

Zadanie: następne wydanie MigrationGuard, po którym nic z tego, co obiecuje README, nie zawodzi dużego zespołu pierwszego dnia. Sześć punktów: (1) indeks współbieżny i online rozpoznany z adnotacji providera; (2) migracja bez `Down` nie przerywa analizy; (3) pusty powód w `[SafeToRun]` odrzucany; (4) plik i linia migracji w wynikach, z PDB, w SARIF i raporcie tekstowym, z mapowaniem ścieżek z CI; (5) linia pokrycia w raporcie; (6) `SECURITY.md`, polityka wersji, atestacje pochodzenia i SBOM w wydaniu · Zadanie finansowe: nie

Skrót źródła „pełnomocnictwo” w tym planie znaczy: pełnomocnictwo właściciela z 2026-12-21 do samodzielnego rozstrzygania decyzji na korzyść jakości; przed 1.0 zgodność wstecz nie jest ograniczeniem. Plan nie zmienia kodów wyjścia 0/1/2, opcji CLI ani kluczy `migrationguard.json`.

## Stan obecny

Sprawdzone 2026-12-21 na `master` `14449a3`. „Odtworzone” znaczy: uruchomione na klonie repozytorium poza katalogiem projektu.

**Indeksy**
- Na PostgreSQL i SQL Server MC0003 zgłasza każdą `CreateIndexOperation` z `Up` na tabeli, która istniała wcześniej, i nie czyta adnotacji — `src/MigrationGuard.Core/Rules/CreateIndexRule.cs:32-43`. Komentarz „EF's model has no "concurrent" index” (`CreateIndexRule.cs:9`) i to samo zdanie w `docs/rules/MC0003.md:10` są nieprawdziwe.
- Odtworzone: indeks z `Npgsql:CreatedConcurrently=true` na profilu PostgreSQL 16 daje `MC0003 error`, indeks z `SqlServer:Online=true` na SQL Server 2022 daje `MC0003 warning`.
- Npgsql generuje `CREATE INDEX CONCURRENTLY` poza transakcją od adnotacji `Npgsql:CreatedConcurrently` równej `true`. Odtworzone na 8.0.11, 10.0.3, 10.0.4 i 11.0.0. SQL Server dopisuje `ONLINE = ON` od adnotacji `SqlServer:Online` — `SqlServerMigrationsSqlGenerator.cs` w tagach EF Core v8.0.10 (linia 1859) i v11.0.0 (linia 2292).
- MC0018 działa tylko na PostgreSQL i zgłasza każdą `DropIndexOperation` z `Up` — `src/MigrationGuard.Core/Rules/DropIndexRule.cs:22-35`. Npgsql 11.0.0 przy usuwaniu indeksu współbieżnego sam dodaje adnotację i generuje `DROP INDEX CONCURRENTLY`, więc to też fałszywy błąd. Npgsql 8.0.11, 10.0.3 i 10.0.4 nie dodają adnotacji, a dopisaną ręcznie ignorują: powstaje zwykłe `DROP INDEX`. Odtworzone.
- Skrypt `dotnet ef migrations script --idempotent` nie obsługuje indeksu współbieżnego w żadnej postaci. Npgsql 10.0.4 i 11.0.0 rzuca `NotSupportedException` przy adnotacji; 8.0.11 i 10.0.3 tworzy instrukcję, której PostgreSQL nie wykona w bloku `DO`. Surowe `Sql("CREATE INDEX CONCURRENTLY …", suppressTransaction: true)`, czyli dzisiejsza rada narzędzia (`src/MigrationGuard.Core/Providers/PostgreSqlProfile.cs:28-30`), jest opakowywane w `DO` na wszystkich czterech wersjach. Odtworzone samo generowanie skryptów, bez bazy; zakaz `CONCURRENTLY` w bloku `DO` podaje komunikat Npgsql.
- Wersja providera jest w referencjach zestawu z migracjami (odczytane 8.0.11.0, 10.0.4.0, 11.0.0.0 z fixture'ów repo). Zestaw, który nie używa żadnego typu Npgsql, tej referencji nie ma.

**Migracja bez `Down`**
- `MigrationLoader.Read` czyta `DownOperations` bez zabezpieczenia — `src/MigrationGuard.Core/MigrationLoader.cs:85-89`. Bazowe `Migration.Down` rzuca `NotSupportedException` (EF Core v8.0.10, v10.0.0, v11.0.0, `Migration.cs:141-142`).
- Odtworzone: `MigrationCheck.Analyze` kończy się tym wyjątkiem. CLI kończy się kodem 2 („could not analyze”) i gubi znalezisko MC0001 z `Up` tej samej migracji.
- `DownOperations` czyta tylko MC0009 — `src/MigrationGuard.Core/Rules/IrreversibleDownRule.cs:15`.

**Wyciszenia**
- Atrybut odrzuca tylko `null` — `src/MigrationGuard.Annotations/SafeToRunAttribute.cs:18-19`. Odtworzone: `[SafeToRun("MC0001", "")]` wycisza regułę w obu trybach, a raport pokazuje pusty powód.
- O wyciszeniu decyduje `MigrationInfo.IsSuppressed`, a powód wybiera `MigrationAnalyzer.SuppressionReason` (pierwszy pasujący atrybut) — `src/MigrationGuard.Core/MigrationInfo.cs:34-35`, `src/MigrationGuard.Core/Engine/MigrationAnalyzer.cs`.

**Lokalizacja**
- `Diagnostic` nie ma pliku ani linii — `src/MigrationGuard.Core/Diagnostic.cs`. SARIF podaje wyłącznie `logicalLocations` — `src/MigrationGuard.Tool/SarifReport.cs`, metoda `ResultObject`.
- GitHub wymaga `physicalLocation` w każdym wyniku ([SARIF support for code scanning](https://docs.github.com/en/code-security/code-scanning/integrating-with-code-scanning/sarif-support-for-code-scanning)). Autor innego lintera zmierzył, że jeden wynik bez niej odrzuca całe wgranie: `locationFromSarifResult: expected a physical location` ([zgłoszenie](https://github.com/toshtag/fairux-linter/issues/90)). README obiecuje adnotacje przez SARIF (`README.md`, „Continuous integration”). Na naszym pliku tego nie sprawdzono.
- Ta sama dokumentacja oznacza jako wymagane `shortDescription.text`, `fullDescription.text` i `help.text` reguły; nasz SARIF ich nie ma. Pola `helpUri` nie wymienia, a przykład minimalny na tej stronie pomija opisy.
- `partialFingerprints` jest tam oznaczone jako wymagane, ale akcja `upload-sarif` wylicza je z plików źródłowych, gdy ich brakuje. Przy wgraniu przez REST bez nich mogą powstać zdublowane alerty (ta sama strona). Nasz SARIF ich nie ma.
- Ta dokumentacja nie wspomina o `suppressions`. Osobna akcja [dismiss-alerts](https://github.com/advanced-security/dismiss-alerts) zamyka alerty na podstawie tego pola. Wniosek: GitHub sam go nie honoruje, więc zaakceptowane znaleziska pokażą się jako otwarte alerty.
- Adnotacja w PR pojawia się tylko wtedy, gdy wszystkie linie alertu są w diffie PR (ta sama dokumentacja).
- `MigrationBuilder.Operations` jest wirtualne w EF Core v8.0.10, v10.0.0 i v11.0.0, a każda metoda buildera dopisuje operację przez tę właściwość. Prototyp: builder, który w tej właściwości zapisuje ślad stosu i ramkę `Up`, dał dokładną linię instrukcji dla każdej operacji, także w pętli, w lambdzie i w metodzie pomocniczej. Sprawdzone na zestawach Release net8.0/EF 8 i net11.0/EF 11 ładowanych przez osobny `AssemblyLoadContext`, z PDB obok pliku i wbudowanym. 2000 operacji zajęło ok. 40 ms.
- Prototyp ma dwie dziury. Bez PDB nie ma pliku. Przy `DOTNET_TieredCompilation=0` ramka `Up` znika, gdy ostatnią instrukcją jest metoda pomocnicza (wywołanie ogonowe).
- `System.Reflection.Metadata` (część runtime, bez nowej paczki) odczytuje pierwszą linię `Up` z PDB obok pliku i wbudowanego. Sprawdzone na fixture'ach repo.
- Build z `ContinuousIntegrationBuild=true` zapisuje w PDB ścieżki `/_/tests/MigrationGuard.Fixtures/Migrations/….cs`, a zwykły build ścieżki bezwzględne maszyny. Sprawdzone na fixture'ach. CI repo włącza ten tryb samo — `Directory.Build.props`, `ContinuousIntegrationBuild`.

**Pokrycie**
- Raport nie mówi, ile operacji przejrzano. Na ścieżce „no issues found” nie ma żadnej liczby poza przypadkiem z baseline — `src/MigrationGuard.Core/DiagnosticFormatter.cs:27-36`, `src/MigrationGuard.Tool/ConsoleReport.cs`. Wyłączenie MC0010 albo wyciszenie go ukrywa surowy SQL.
- Definicja nieocenionego SQL istnieje: `SqlOperation` z `Up`, dla której `Ops.IsOwnAdvice` jest fałszem — `src/MigrationGuard.Core/Rules/RawSqlRule.cs:17-20`.

**Wydanie**
- `.github/workflows/release.yml` buduje, testuje, pakuje i wypycha na nuget.org z tagu, bez atestacji, SBOM i GitHub Release. Polityka Trusted Publishing jest związana z nazwą pliku `release.yml` (komentarz w tym pliku).
- Repo nie ma `SECURITY.md` ani opisanej polityki wersji. Prywatne zgłaszanie podatności jest wyłączone, code scanning nie ma żadnej analizy, `master` nie ma ochrony ani rulesetów (odczyt `gh api` 2026-12-21).
- Punkt odniesienia testów: 538 zielonych przebiegów w Release.

## Decyzje

**1. Indeksy**
- MC0003 milczy, gdy operacja ma ustawioną na `true` adnotację skonfigurowanego providera: `Npgsql:CreatedConcurrently` na PostgreSQL, `SqlServer:Online` na SQL Server. Wartość `false`, brak adnotacji albo adnotacja innego providera zgłaszają jak dziś. Nazwę adnotacji podaje profil providera, tak jak dla kolumn identity (`ProviderProfile.IdentityValueGenerationAnnotation`) — źródło: zadanie pkt 1; warunek jest taki sam jak w generatorach SQL obu providerów.
- MC0018 na PostgreSQL milczy przy tej samej adnotacji tylko wtedy, gdy zestaw z migracjami był skompilowany z Npgsql EF w wersji głównej 11 albo nowszej. Przy starszej albo nieznanej wersji zgłasza — źródło: zadanie pkt 1 („Uwzględnij […] wersje providera”) i pełnomocnictwo. Starsze wersje ignorują adnotację, więc milczenie ukryłoby prawdziwą blokadę.
- Rady MC0003 i MC0018 podają oba sposoby (surowy SQL i wersję z providera) oraz jedno zdanie o `--idempotent`: PostgreSQL nie wykona `CONCURRENTLY` w takim skrypcie, więc trzeba użyć skryptu nieidempotentnego, `dotnet ef database update` albo migration bundle. Tekst jest stały, bez zależności od wersji, bo ograniczenie dotyczy wszystkich sprawdzonych wersji i obu sposobów. Rada MC0018 zaznacza, że wariant providera wymaga Npgsql EF 11 — źródło: zadanie pkt 1; pełnomocnictwo.
- Gdy zespół użyje `IsCreatedConcurrently()`, reguła milczy, więc raport nie przypomni o `--idempotent`. To świadoma decyzja: narzędzie nie wie, jak zespół wdraża, a stała notatka przy każdym poprawnym indeksie byłaby fałszywym alarmem. Ograniczenie opisują osobny akapit `docs/rules/MC0003.md` i README — źródło: pełnomocnictwo.
- Rada MC0003 dla SQL Server wymienia `IsCreatedOnline()` i zostaje przy uwadze o edycji. Milczenie MC0003 jest poprawne także na edycji bez operacji online: Microsoft dokumentuje błąd 1712 o wadze 16, „Online index operations can only be performed in Enterprise edition of SQL Server” ([lista błędów](https://learn.microsoft.com/en-us/sql/relational-databases/errors-events/database-engine-events-and-errors-1000-to-1999)), więc instrukcja pada zamiast po cichu blokować. Odnośnik trafia do `docs/rules/MC0003.md` — źródło: polityka faktów z `docs/SPEC.md`; pełnomocnictwo. Strona `CREATE INDEX` nie łączy tego błędu wprost z `ONLINE = ON`; to połączenie jest wnioskiem, więc zgodnie z tą polityką zdanie o nieobsługiwanej edycji dostaje w `MC0003.md` znacznik `> ⚠️ TODO: verify`. Edycja w konfiguracji należy do późniejszego etapu.

**2. Migracja bez `Down`**
- `NotSupportedException` i `NotImplementedException` z odczytu `Down` oznaczają „migracja jest nieodwracalna”: lista operacji `Down` jest pusta, a `Up` jest analizowane normalnie. Obejmuje to brak `Down` i częsty zapis `Down` rzucający jeden z tych wyjątków — źródło: zadanie pkt 2; pełnomocnictwo. To najczęstsze sposoby powiedzenia „tej migracji nie cofamy”, a obu dotyczy ten sam błąd.
- Każdy inny wyjątek z `Down` oraz każdy wyjątek z `Up` zachowuje się jak dziś: wychodzi z `MigrationCheck`, a w CLI daje „could not analyze” i kod 2 — źródło: ADR-002, zasada, że nieprzeczytana migracja nigdy nie jest zielona.
- MC0009 milczy dla migracji bez `Down`: cofnięcie kończy się wyjątkiem, więc nie niszczy danych. Raport nie dostaje nowej informacji o nieodwracalności, bo zadanie jej nie wymaga — źródło: pełnomocnictwo.

**3. Pusty powód**
- Powód pusty albo z samych białych znaków nie wycisza niczego. Znalezisko zostaje na swoim poziomie, a raport zawsze dostaje notatkę z nazwą migracji i regułą, także gdy reguła nic nie znalazła. Działa to tak samo w teście, w CLI i w SARIF. Znalezisko Error przerywa więc build, a Warning zostaje ostrzeżeniem — źródło: zadanie pkt 3; pełnomocnictwo.
- Sprawdza to silnik, a nie konstruktor atrybutu. Wyjątek z konstruktora wychodziłby z refleksji bez nazwy migracji, w teście jako surowy wyjątek, i mógłby trafić w kod produkcyjny, który czyta atrybuty klasy — źródło: pełnomocnictwo.
- Gdy migracja ma dla tej samej reguły atrybut z powodem i drugi bez, działa ten z powodem, a o drugim mówi notatka — źródło: pełnomocnictwo.

**4. Plik i linia**
- Lokalizacja wskazuje instrukcję w `Up`, która utworzyła operację, a nie tylko początek metody — źródło: zadanie pkt 4 („Plik i linia migracji w wynikach”); pełnomocnictwo. Recenzent widzi adnotację przy operacji, a w dużej migracji to jedyne użyteczne miejsce.
- Mechanizm: loader sam wywołuje `Up` z builderem, który przy dopisywaniu operacji zapamiętuje miejsce wywołania. Zapas: pierwsza linia `Up` odczytana z PDB przez `System.Reflection.Metadata`. Gdy i tego nie ma, lokalizacji nie ma. Dla `Down` lokalizacji nie zbieramy, bo żadna reguła jej nie potrzebuje — źródło: pełnomocnictwo, prototyp z „Stan obecny”.
- Jeżeli migracja nadpisuje samą właściwość `UpOperations`, loader czyta tę właściwość jak dziś i używa tylko zapasu — źródło: pełnomocnictwo. EF wykonuje to, co zwraca właściwość, więc analiza nie może się od niej różnić.
- Wyjątek z `Up` wychodzi z loadera w oryginalnym typie, bez opakowania przez refleksję. Inaczej CLI pokazałoby zły komunikat i zgubiło podpowiedź o brakującej zależności — źródło: decyzja 2 („jak dziś”); `src/MigrationGuard.Tool/ToolRunner.cs:160-164` i `213-221`.
- Brak albo uszkodzenie PDB nigdy nie zmienia wyniku analizy ani kodu wyjścia. Bez Roslyn, bez czytania plików źródłowych i bez nowej paczki — źródło: `docs/SPEC.md` §2 i §8.
- Powstaje ADR-005, bo zmienia się sposób czytania `Up` opisany w ADR-001 i ADR-002 — źródło: zasada zapisywania decyzji architektonicznych w `docs/adr`.
- Reguły zgłaszające całą migrację wskazują pierwszą operację, która je wywołała: MC0007 zmianę danych, MC0008 operację na dużej tabeli, MC0009 uzupełnienie danych, MC0010 nierozpoznany SQL — źródło: pełnomocnictwo.
- Kontrakt publiczny: rekord `SourceLocation(string FilePath, int Line)`; ostatni, opcjonalny parametr `SourceLocation? Location = null` w `Diagnostic`; w `MigrationInfo` właściwość `SourceLocation? Location` (pierwsza linia `Up`) i metoda `SourceLocation? LocationOf(MigrationOperation operation)`, która dla nieznanej operacji zwraca `null`. Konstruktor `MigrationInfo` przyjmuje obie rzeczy jako opcjonalne parametry (lokalizacje operacji jako słownik po tożsamości obiektu), więc ręcznie zbudowana migracja działa bez nich — źródło: pełnomocnictwo.
- Własna reguła podaje lokalizację przez `Location: migration.LocationOf(op)`. Jeżeli jej nie poda, silnik wstawia `migration.Location` — źródło: pełnomocnictwo; wbudowane i własne reguły mają działać tak samo (`README.md`, „Writing your own rule”).
- Raport tekstowy pokazuje pod znaleziskiem linię `at: <plik>:<linia>`, a bez lokalizacji nie pokazuje jej wcale. `MigrationCheck` wypisuje ścieżkę z PDB bez zmian, CLI ścieżkę względem repozytorium — źródło: zadanie pkt 4; pełnomocnictwo. W teście ścieżka lokalna jest klikalna w IDE.
- Mapowanie ścieżek w CLI. Punktem startu jest istniejące `RunOptions.WorkingDirectory` (`src/MigrationGuard.Tool/RunOptions.cs:20`); jego komentarz mówi dziś tylko o `--baseline-ref` i trzeba go poprawić. Katalogiem głównym jest ten katalog albo najbliższy nadrzędny, który zawiera `.git` (katalog albo plik), a gdy takiego nie ma, katalog startowy. Kolejno:
  1. ścieżka pod katalogiem głównym → względna;
  2. inaczej najdłuższa końcówka ścieżki, dla której istnieje plik pod katalogiem głównym. Obejmuje to `/_/…`, inny katalog agenta CI i PDB z Windows czytane na Linuksie;
  3. inaczej ścieżka z PDB, w SARIF jako bezwzględny adres `file://`, z notatką. Jeżeli próba pokaże, że GitHub odrzuca taki plik, wynik w SARIF jest traktowany jak wynik bez lokalizacji, z tym samym ostrzeżeniem, a tekst nadal pokazuje ścieżkę z PDB.

  Źródło: zadanie pkt 4 („z mapowaniem ścieżek z buildów CI”); pełnomocnictwo. Nowej opcji CLI nie ma, bo te trzy kroki obejmują znane przypadki. Narzędzie nie sprawdza istnienia plików poza katalogiem głównym i odrzuca końcówki z `..`, bo ścieżka pochodzi z analizowanego zestawu.
- SARIF: każdy wynik z lokalizacją ma `physicalLocation` z adresem względnym (znaki specjalne zakodowane), `uriBaseId` `%SRCROOT%` i `region.startLine`; `logicalLocations` z nazwą migracji zostaje. `originalUriBaseIds` opisuje `%SRCROOT%` słowami, bez ścieżki maszyny — źródło: dokumentacja GitHuba o SARIF; pełnomocnictwo.
- SARIF bez lokalizacji: wynik ma tylko `logicalLocations`, a plik i stderr dostają ostrzeżenie, ile znalezisk nie ma pliku, że GitHub odrzuci takie wgranie i że trzeba dołączyć PDB (`DebugType` `portable` albo `embedded`). Kod wyjścia bez zmian — źródło: zadanie pkt 4 („sensownym zachowaniem bez PDB”); pełnomocnictwo. Treść ostrzeżenia ma odpowiadać temu, co pokaże krok 0 próby. Zmyślona ścieżka byłaby gorsza niż głośny błąd, a pominięcie wyniku dałoby fałszywą zieleń. Inni odbiorcy SARIF nadal dostają pełną listę.
- Opis reguł w SARIF dostaje `shortDescription`, `fullDescription` i `help` z odnośnikiem do strony reguły. `shortDescription` to nagłówek strony reguły bez dopisku w nawiasie i bez znaków Markdown, bo poziom da się zmienić w konfiguracji. `fullDescription` to jedno zdanie o ryzyku, niezależne od providera, trzymane obok tytułu. `help.text` to `How to fix it: <adres strony reguły>` — źródło: pola wymagane w dokumentacji GitHuba; README obiecuje, że wynik prowadzi do strony reguły; brzmienie: pełnomocnictwo.
- `partialFingerprints` narzędzie nie wylicza, bo robi to `upload-sarif`, a README pokazuje tylko tę drogę i wymaga checkoutu w tym zadaniu — źródło: dokumentacja GitHuba; pełnomocnictwo.
- Zaakceptowane znaleziska (`[SafeToRun]`) zostają w SARIF jako wyniki z `suppressions`, jeżeli próba wgrania pokaże, że GitHub nie otwiera dla nich alertów. Jeżeli otwiera, przechodzą do `toolExecutionNotifications` na poziomie `note`, z regułą, migracją i powodem — źródło: pełnomocnictwo. Otwarty alert przy operacji, którą zespół zaakceptował, to fałszywy alarm. Rozstrzyga próba z sekcji Weryfikacja.

**5. Pokrycie**
- Raport ma zawsze jedną linię, także gdy nie ma znalezisk: `Coverage: rules ran on <N> of <M> operations; <K> raw SQL operation(s) were not analyzed.` Przy K = 0 część po średniku znika. M to operacje `Up` przeanalizowanych migracji, K to surowy SQL według definicji MC0010, N = M − K — źródło: zadanie pkt 5; brzmienie: pełnomocnictwo.
- Sformułowanie „rules ran on” jest celowe. Nie obiecuje, że dla każdego rodzaju operacji istnieje reguła; README mówi to wprost.
- Liczy silnik, niezależnie od poziomu, wyłączenia i wyciszenia MC0010. Migracje z baseline i nieprzeczytane nie wchodzą do liczb; te drugie podaje dalej „not analyzed”. Przy zerze operacji linii nie ma, także w wyniku zbudowanym ręcznie z samych diagnostyk. Liczby są w `AnalysisResult` jako `OperationCount` (M) i `UnanalyzedSqlCount` (K) — źródło: pełnomocnictwo.
- W SARIF pokrycie jest notyfikacją `note`, a CLI powtarza je na stderr, tak jak dzisiejsze notatki — źródło: pełnomocnictwo; konwencja `SarifReport.WriteSideChannel`.

**6. Zaufanie do paczek**
- Każda z czterech paczek dostaje własny SBOM w formacie CycloneDX JSON, zrobiony przypiętym narzędziem `CycloneDX` z lokalnego manifestu narzędzi — źródło: zadanie pkt 6; format i podział: pełnomocnictwo. Wspólny plik przypisałby paczce `MigrationGuard.Annotations`, która nie ma zależności, cudze zależności. Próba na czterech projektach: kod 0, `serialNumber` wymagany przez atestację jest obecny.
- SBOM jest osobnym plikiem, nie częścią paczki — źródło: pełnomocnictwo. `Microsoft.Sbom.Targets` przepakowuje gotowe `.nupkg` i ma otwarte błędy ([#920](https://github.com/microsoft/sbom-tool/issues/920), [#1425](https://github.com/microsoft/sbom-tool/issues/1425)).
- Atestacje robi `actions/attest@v4`: pochodzenie dla każdego `.nupkg` i `.snupkg`, a SBOM dla każdego `.nupkg` — źródło: zadanie pkt 6; wybór akcji: [dokumentacja `actions/attest`](https://github.com/actions/attest), która zastępuje nią osobną akcję do SBOM.
- Oryginalne paczki i SBOM trafiają do GitHub Release — źródło: pełnomocnictwo. nuget.org dopisuje do paczki swój podpis, więc plik pobrany stamtąd ma inny hash i `gh attestation verify` go odrzuci. Bez kopii w Release atestacji nie dałoby się użyć.
- Workflow tworzy Release jako szkic, a publikuje go właściciel — źródło: pełnomocnictwo. Decyzja o publicznym ogłoszeniu zostaje u człowieka, który może też poprawić treść noty w szkicu.
- Budowanie, publikacja i szkic Release to osobne zadania na jednym artefakcie. Ponowienie publikacji albo szkicu używa wtedy tych samych plików, a kod repo nie działa z prawem zapisu do repozytorium — źródło: pełnomocnictwo.
- SBOM powstaje także w zwykłym CI, żeby wydanie nie było jego pierwszą próbą — źródło: pełnomocnictwo.
- `SECURITY.md`: podatności zgłasza się prywatnie przez GitHub (`https://github.com/Mefju08/Migration-Guard/security/advisories/new`), bez adresu e-mail. Odpowiedź bez gwarantowanego terminu, bo projekt prowadzi jedna osoba. Poprawki dostaje tylko najnowsza wersja minor — źródło: zadanie pkt 6; pełnomocnictwo.
- `SECURITY.md` mówi wprost, że narzędzie i `MigrationCheck` wykonują kod analizowanego zestawu, więc nie wolno uruchamiać ich na niezaufanych plikach, oraz że nie łączą się z bazą — źródło: ADR-002, `docs/SPEC.md` §8.
- Polityka wersji — źródło: zadanie pkt 6; treść: pełnomocnictwo:
  - SemVer; cztery paczki mają zawsze ten sam numer;
  - przed 1.0 minor może łamać zgodność i każda taka zmiana jest w nocie wydania; patch nie łamie;
  - nowa reguła i podniesiony poziom tylko w minor, bo mogą przerwać czyjś build; usunięcie fałszywego alarmu może być w patchu;
  - wspierane wersje .NET i EF Core są takie jak w sekcji „Compatibility” README; porzucenie którejś następuje tylko w minor, z zapowiedzią w nocie.

**Wspólne**
- Wersja 0.6.0 — źródło: zadanie („proponowany numer 0.6.0”).
- Dokumentacja produktu, ADR i komunikaty po angielsku, wpis w `docs/NOTES.md` po polsku — źródło: konwencja istniejących plików.

## Zmiany

**Silnik i reguły (punkty 1, 2, 3, 5)**
- `ProviderProfile` podaje nazwę adnotacji indeksu budowanego bez blokady i minimalną wersję główną providera dla usuwania; ustawiają ją tylko profile PostgreSQL i SQL Server. Nowe teksty rad — `src/MigrationGuard.Core/Providers/ProviderProfile.cs`, `PostgreSqlProfile.cs`, `SqlServerProfile.cs`.
- `MigrationInfo` niesie wersję paczki providera, z którą skompilowano zestaw (`Version? ProviderPackageVersion`, `null`, gdy nieznana; opcjonalny parametr konstruktora); ustawia ją loader z referencji zestawu — `src/MigrationGuard.Core/MigrationInfo.cs`, `MigrationLoader.cs`.
- MC0003 i MC0018 według decyzji 1, z poprawionym komentarzem — `src/MigrationGuard.Core/Rules/CreateIndexRule.cs`, `DropIndexRule.cs`.
- Odczyt `Down` według decyzji 2 — `src/MigrationGuard.Core/MigrationLoader.cs`.
- Wyciszenie wymaga niepustego powodu; notatka o odrzuconym atrybucie powstaje w silniku. Dokumentacja atrybutu mówi, co się dzieje przy pustym powodzie — `src/MigrationGuard.Core/MigrationInfo.cs`, `Engine/MigrationAnalyzer.cs`, `src/MigrationGuard.Annotations/SafeToRunAttribute.cs`.
- `AnalysisResult` niesie liczbę operacji i liczbę nieocenionego SQL; oba raporty tekstowe i SARIF pokazują pokrycie — `Engine/AnalysisResult.cs`, `Engine/MigrationAnalyzer.cs`, `DiagnosticFormatter.cs`, `src/MigrationGuard.Tool/ConsoleReport.cs`, `SarifReport.cs`. Definicja nieocenionego SQL jest jedna, wspólna z MC0010 — `Rules/RawSqlRule.cs`, `Rules/Ops.cs`.

**Lokalizacja i SARIF (punkt 4)**
- Publiczny typ lokalizacji (plik, linia), opcjonalna lokalizacja w `Diagnostic`, a w `MigrationInfo` lokalizacja migracji i lokalizacja wskazanej operacji — `src/MigrationGuard.Core/Diagnostic.cs`, `MigrationInfo.cs`, nowy plik w `src/MigrationGuard.Core/`.
- Loader zbiera lokalizacje operacji i czyta zapasową linię `Up` z PDB — `MigrationLoader.cs`, nowy plik w `src/MigrationGuard.Core/`.
- Każda wbudowana reguła podaje lokalizację operacji, a silnik uzupełnia brakującą — `src/MigrationGuard.Core/Rules/*Rule.cs`, `Engine/MigrationAnalyzer.cs`.
- Linia `at:` w obu raportach tekstowych — `DiagnosticFormatter.cs`, `ConsoleReport.cs`.
- Mapowanie ścieżek względem repozytorium, wykonywane raz przed raportem — nowy plik w `src/MigrationGuard.Tool/`, `ToolRunner.cs`.
- `physicalLocation`, `%SRCROOT%`, opisy reguł i ostrzeżenie o braku plików w SARIF — `SarifReport.cs`; tytuły reguł — `src/MigrationGuard.Core/Rules/RuleDocs.cs`.
- Workflow, który przy PR wgrywa SARIF z fixture'ów do code scanning — nowy `.github/workflows/code-scanning.yml`:
  - działa tylko dla PR z tego samego repozytorium i nie dla Dependabota, bo inne przebiegi mają token bez prawa zapisu;
  - uprawnienia zadania: `contents: read`, `security-events: write`;
  - buduje rozwiązanie, uruchamia narzędzie na `FixturesContext` z `--format sarif` i wymaga kodu 1 (fixture'y celowo mają błędy);
  - wymaga, żeby każdy wynik miał `physicalLocation` wskazujące plik istniejący w checkoucie;
  - wgrywa plik z własną kategorią i czeka na przetworzenie, więc odrzucenie przez GitHuba daje czerwone zadanie;
  - nie działa na `master`, żeby celowo złe fixture'y nie zostawiły stałych alertów w publicznym repo.
- ADR-005 „Source locations”: kontekst, warianty z tabeli niżej, decyzja, zapasy, prywatność ścieżek; ADR-001 i ADR-002 dostają odnośnik — `docs/adr/`.

**Fixture'y (wygenerowane `dotnet ef`, jak dotychczasowe; usunięcie `Down` i atrybut `[SafeToRun]` dopisane potem ręcznie, z komentarzem w pliku)**
- e1, PostgreSQL: indeks z `IsCreatedConcurrently()`; migracja bez `Down`, której `Up` ma znalezisko; migracja z pustym powodem wyciszenia. EF 11: dodanie i usunięcie indeksu współbieżnego. SQL Server: indeks z `IsCreatedOnline()` — `tests/MigrationGuard.Fixtures/`, `tests/MigrationGuard.FixturesEf11/`.
- e2, PostgreSQL: jedna migracja z aktywnym znaleziskiem i jedna z wyciszeniem z powodem, potrzebne próbie wgrania SARIF w tym samym PR — `tests/MigrationGuard.Fixtures/`.
- Nowe migracje zmieniają liczby w testach end-to-end i w przykładach README.

**Zaufanie do paczek (punkt 6)**
- `SECURITY.md` w katalogu głównym, według decyzji 6 — `SECURITY.md`.
- Manifest narzędzi z `CycloneDX` 6.3.2 — `.config/dotnet-tools.json`.
- Workflow wydania, z podziałem na trzy zadania; nazwa pliku i wyzwalacz bez zmian — `.github/workflows/release.yml`:
  1. budowanie: restore, build, test, pack, cztery SBOM, atestacje, upload artefaktu z paczkami, SBOM i notą `docs/releases/<tag>.md`. Brak pliku noty przerywa to zadanie. Uprawnienia: `contents: read`, `id-token: write`, `attestations: write`;
  2. publikacja: pobranie artefaktu, logowanie OIDC i push na nuget.org. Uprawnienia: `contents: read`, `id-token: write`;
  3. szkic Release: pobranie tego samego artefaktu, sprawdzenie, że Release ani szkic dla tagu nie istnieje, utworzenie szkicu z notą, `.nupkg`, `.snupkg` i SBOM. Uprawnienie: `contents: write`. Nie buduje ani nie uruchamia kodu repo. Polecenie tworzące szkic jest wyłącznie treścią workflow i działa dopiero po tagu właściciela; sesja implementacji go nie uruchamia.

  Wersja z tagu trafia także do `restore`, bo SBOM bierze wersje paczek MigrationGuard z wyniku restore: w próbie bez tego pokazał 0.5.0 przy wydaniu 0.6.0, a z tym 0.6.0. Narzędzie SBOM działa bez własnego restore, z projektami repo jako składnikami, z adresami purl oraz z nazwą i wersją paczki.
- CI robi te same cztery SBOM tą samą komendą, sprawdza, że każdy ma `serialNumber` oraz właściwą nazwę i wersję, i dołącza je do artefaktu — `.github/workflows/ci.yml`.

**Dokumentacja i wersja**
- README: linie `at:` i `Coverage:` w przykładach; `[SafeToRun]` z pustym powodem; migracje bez `Down`; indeks współbieżny i online z providera oraz `--idempotent`; co znaczy „rules ran on”; skąd biorą się pliki i linie, co robić przy braku PDB i przy innym układzie katalogów w kontenerze; przykład CI z `upload-sarif@v4`; lokalizacja we własnej regule; sekcje „Versioning and support” i „Verifying a release”; odnośniki `/blob/v0.5.0/` → `/blob/v0.6.0/` — `README.md`.
- Strony reguł zgodne z nowym zachowaniem — `docs/rules/MC0003.md`, `MC0018.md`, `MC0009.md` (brak `Down`), `MC0010.md` (związek z pokryciem).
- `docs/SPEC.md`: w e1 §4 (linia pokrycia) i §5 (MC0003 i adnotacje providera), w e2 §2 (sposób czytania `Up`) i §4 (lokalizacja w `Diagnostic`).
- README, „How it works”: opis czytania `Up` zgodny z ADR-005. README, „Writing your own rule”: przykład własnego uruchomienia silnika używa `FormatReport(result)` zamiast `FormatReport(result.Diagnostics)`, bo tylko pełny wynik ma pokrycie i notatki — `README.md:488`, `README.md:495-502`.
- Nota wydania po angielsku, z pełną listą zmian łamiących i poleceniami weryfikacji; workflow używa jej jako treści szkicu Release — nowy `docs/releases/v0.6.0.md`.
- Wpis o wydaniu 0.6.0 z decyzjami i zmianami łamiącymi — `docs/NOTES.md`. Wersja — `Directory.Build.props`.

**Zmiany łamiące do noty wydania (`docs/releases/v0.6.0.md`)**
- `[SafeToRun]` z pustym powodem przestaje wyciszać; build może zacząć padać.
- MC0003 milczy dla indeksu współbieżnego i online, MC0018 dla współbieżnego usuwania w Npgsql EF 11.
- Migracja bez `Down` w CLI: zamiast kodu 2 kod zależny od znalezisk w `Up`.
- Raport tekstowy ma nowe linie `at:` i `Coverage:`; skrypty czytające tekst trzeba dostosować.
- SARIF: nowe lokalizacje, opisy reguł i notyfikacja pokrycia; ewentualnie inne miejsce zaakceptowanych znalezisk (wynik próby).
- `Diagnostic`, `MigrationInfo`, `AnalysisResult` i `ProviderProfile` mają nowych członków, a konstruktory nowe parametry. Własne reguły trzeba przekompilować.

## Przepływ

```mermaid
flowchart TD
    A[Zestaw z migracjami] --> L[MigrationLoader]:::chg
    P[(PDB obok albo wbudowane)]:::add -. pierwsza linia Up .-> L
    L -->|Up: operacje i miejsca wywołań| M[MigrationInfo]:::chg
    L -->|Down rzuca NotSupported albo NotImplemented: pusta lista| M
    L -->|inny wyjątek| X[test: wyjątek / CLI: could not analyze, kod 2]
    M --> R[Reguły; MC0003 i MC0018 czytają adnotacje providera]:::chg
    R --> E[Silnik: powód wyciszenia, brakująca lokalizacja, pokrycie]:::chg
    E --> T[MigrationCheck: tekst z at: i Coverage:]:::chg
    E --> S[CLI: mapowanie ścieżek na repozytorium]:::add
    S --> C[Raport tekstowy]:::chg
    S --> J[SARIF z physicalLocation]:::chg
    S -->|brak pliku| W[Ostrzeżenie w SARIF i na stderr]:::add
    J --> G[GitHub code scanning]
    subgraph Wydanie z tagu
      B[Budowanie, testy, paczki]:::chg --> O[SBOM i atestacje]:::add --> N[Push na nuget.org] --> D[Szkic GitHub Release]:::add --> H[Właściciel sprawdza i publikuje]:::add
    end
    classDef add fill:#d7f5dd,stroke:#2e7d32,color:#000
    classDef chg fill:#fff3cd,stroke:#b8860b,color:#000
```

Legenda: zielone — nowe, żółte — zmienione, bez koloru — bez zmian. Plan niczego nie usuwa.

## Etapy

Każdy etap to osobny PR. e1 i e2 idą po kolei, bo zmieniają te same pliki (`MigrationLoader`, `MigrationInfo`, `MigrationAnalyzer`, oba raporty). e3 jest niezależny. e4 zbiera dokumentację, żeby README i wersja miały jednego właściciela.
- e1: punkty 1, 2, 3 i 5 ze stronami reguł — pliki: `src/MigrationGuard.Core/`, `src/MigrationGuard.Annotations/`, `src/MigrationGuard.Tool/ConsoleReport.cs`, `src/MigrationGuard.Tool/SarifReport.cs`, `tests/`, `docs/rules/`, `docs/SPEC.md` — zależy od: brak
- e2: punkt 4 z ADR-005, SPEC i próbą wgrania SARIF — pliki: `src/MigrationGuard.Core/`, `src/MigrationGuard.Tool/`, `tests/`, `docs/adr/`, `docs/SPEC.md`, `.github/workflows/code-scanning.yml` — zależy od: e1
- e3: punkt 6 bez README — pliki: `SECURITY.md`, `.config/dotnet-tools.json`, `.github/workflows/release.yml`, `.github/workflows/ci.yml` — zależy od: brak
- e4: README, notatki, wersja 0.6.0, nota wydania — pliki: `README.md`, `docs/NOTES.md`, `docs/releases/v0.6.0.md`, `Directory.Build.props` — zależy od: e1, e2, e3

Kroki właściciela, poza etapami; e4 kończy się otwarciem PR:
1. Plan na `master`, zanim ruszą sesje etapów we własnych worktree, bo wychodzą one z `origin/master`.
2. Włączenie prywatnego zgłaszania podatności przed merge e3.
3. Merge PR: e1, potem e2; e3 w dowolnej chwili; e4 na końcu.
4. Tag `v0.6.0` na `master` po merge e4.
5. Sprawdzenie atestacji na plikach ze szkicu Release (Weryfikacja) i publikacja szkicu.

## Edge cases

**Indeksy**
- Adnotacja `Npgsql:CreatedConcurrently` równa `false` → MC0003 zgłasza — źródło: warunek generatora Npgsql (`== true`).
- Adnotacja SQL Servera na profilu PostgreSQL (i odwrotnie) → MC0003 zgłasza — źródło: decyzja 1.
- Provider nieznany → MC0003 i MC0018 milczą jak dziś — źródło: `docs/SPEC.md` §6.
- Ręczna adnotacja na `DropIndex` przy Npgsql 8–10 albo bez referencji do Npgsql → MC0018 zgłasza — źródło: decyzja 1.
- Szeroki indeks współbieżny → MC0017 działa bez zmian — źródło: reguła nie dotyczy blokad (`src/MigrationGuard.Core/Rules/WideIndexRule.cs:5-10`).

**Migracja bez `Down`**
- `Down` rzuca `NotSupportedException` albo `NotImplementedException` → jak brak `Down` — źródło: decyzja 2.
- `Down` rzuca inny wyjątek, np. brak zależności → CLI kod 2, test kończy się wyjątkiem — źródło: ADR-002.
- `Up` uzupełnia dane, a `Down` nie ma → MC0009 milczy — źródło: decyzja 2.

**Wyciszenia**
- Powód z samych spacji lub tabulatorów → jak pusty — źródło: decyzja 3.
- Pusty powód na migracji z baseline → bez notatki, bo migracja nie jest analizowana — źródło: `MigrationAnalyzer.cs` (baseline pomija migrację).
- `null` jako powód → wyjątek konstruktora atrybutu jak dziś — źródło: `SafeToRunAttribute.cs:19`.

**Lokalizacja**
- Operacja z pętli, lambdy albo metody pomocniczej → linia w `Up`, z której wywołanie wyszło — źródło: prototyp.
- Operacja dopisana do wcześniej pobranej listy `Operations` → linia, w której listę pobrano — źródło: prototyp; plik jest poprawny.
- Kilka operacji dopisanych naraz przez `AddRange` → wszystkie dostają linię tego wywołania — źródło: pełnomocnictwo.
- `Up` w klasie bazowej z innego pliku → plik klasy bazowej, bo tam jest instrukcja — źródło: prototyp.
- Ramka `Up` zoptymalizowana przez runtime → pierwsza linia `Up` z PDB — źródło: prototyp z `DOTNET_TieredCompilation=0`.
- PDB brak, uszkodzone, od innego buildu albo w starym formacie Windows → brak lokalizacji, analiza bez zmian — źródło: decyzja 4.
- Zestaw załadowany z pamięci (brak ścieżki pliku) → brak lokalizacji — źródło: decyzja 4.
- Narzędzie uruchomione z podkatalogu → ścieżki względem katalogu z `.git` — źródło: GitHub liczy ścieżki od korzenia repozytorium.
- Worktree (`.git` jest plikiem) → traktowany jak korzeń repozytorium — źródło: pełnomocnictwo.
- Ścieżka ze spacją albo znakami spoza ASCII → w SARIF zakodowana, w tekście bez zmian — źródło: SARIF wymaga URI.
- Kontener z innym układem katalogów (`COPY src/ /app/`) → pliku nie da się dopasować; ścieżka z PDB i notatka — źródło: decyzja 4. README radzi budować z zachowanym układem repozytorium.
- Podmoduł gita (`/_1/…`) → jak wyżej — źródło: decyzja 4.

**Pokrycie**
- Wszystkie migracje w baseline → linii pokrycia nie ma, zostają liczniki baseline — źródło: decyzja 5.
- Surowy SQL z `UPDATE`, który zgłasza MC0007 → nadal liczony jako nieoceniony, bo MC0010 też go tak traktuje — źródło: decyzja 5.
- MC0010 wyłączone → linia pokrycia nadal podaje surowy SQL — źródło: decyzja 5.

**Wydanie**
- Paczka pobrana z nuget.org → `gh attestation verify` ją odrzuca; README odsyła do plików z GitHub Release — źródło: decyzja 6.
- Push nie udał się w całości albo po części paczek → ponawia się tylko zadanie publikacji; wysyła te same pliki z artefaktu, a `--skip-duplicate` pomija już przyjęte — źródło: decyzja 6.
- Ponowienie całego przebiegu po udanym pushu → paczki zbudowane od nowa mogą różnić się od opublikowanych. Komentarz w workflow każe ponawiać tylko nieudane zadania — źródło: decyzja 6; różnica plików to wniosek.
- Szkic albo Release dla tagu już istnieje, także po przerwanym tworzeniu szkicu → zadanie niczego nie nadpisuje i kończy się komunikatem: usuń niepełny szkic ręcznie i ponów tylko to zadanie — źródło: pełnomocnictwo.

## Przykłady

- `mb.CreateIndex("IX_a","t","c").Annotation("Npgsql:CreatedConcurrently", true)`, PostgreSQL 16 → brak MC0003 (dziś `MC0003 error`; odtworzone)
- To samo z wartością `false` → `MC0003 error` (warunek generatora Npgsql)
- `mb.CreateIndex("IX_b","t","c").Annotation("SqlServer:Online", true)`, SQL Server 2022 → brak MC0003 (dziś `MC0003 warning`; odtworzone)
- `DropIndex` z adnotacją `Npgsql:CreatedConcurrently=true`: Npgsql EF 11.0.0 → brak MC0018; Npgsql EF 10.0.4 → `MC0018 error` (odtworzone: 11 generuje `DROP INDEX CONCURRENTLY`, 10.0.4 `DROP INDEX`)
- Migracja z `Up` = `DropColumn("c","t")` bez `Down` → `MC0001 error`, CLI kod 1 (dziś wyjątek w teście i kod 2 w CLI; odtworzone)
- `[SafeToRun("MC0001", "")]` na migracji `3_Blank` z `DropColumn` → `MC0001 error`, kod 1 i notatka z `3_Blank` i `MC0001` (dziś kod 0; odtworzone)
- `[SafeToRun("MC0001", "")]` i `[SafeToRun("MC0001", "column unused since 4.1")]` razem → znalezisko zaakceptowane z drugim powodem i notatka o pierwszym (decyzja 3)
- 43 operacje w `Up`, z tego 2 nierozpoznane SQL → `Coverage: rules ran on 41 of 43 operations; 2 raw SQL operation(s) were not analyzed.` (decyzja 5)
- 5 operacji, brak surowego SQL → `Coverage: rules ran on 5 of 5 operations.` (decyzja 5)
- PDB `/_/tests/MigrationGuard.Fixtures/Migrations/20260716160205_CreateCustomerEmailIndex.cs`, bieżący katalog w repo → `tests/MigrationGuard.Fixtures/Migrations/20260716160205_CreateCustomerEmailIndex.cs` (postać ścieżki z buildu w trybie CI, odczytana z PDB)
- PDB `C:\agent\1\s\src\App\Migrations\X.cs`, repo na Linuksie z plikiem `src/App/Migrations/X.cs` → `src/App/Migrations/X.cs` (decyzja 4)
- PDB `/app/App/Migrations/X.cs`, repo z `src/App/Migrations/X.cs` → `file:///app/App/Migrations/X.cs` i notatka (decyzja 4)
- `migrationBuilder.CreateIndex(` w linii 13 pliku `…_CreateCustomerEmailIndex.cs` → `at: …_CreateCustomerEmailIndex.cs:13` i `region.startLine` 13 (linia instrukcji w fixture)
- Zestaw, obok którego brakuje biblioteki providera → CLI kod 2 i ta sama podpowiedź `hint:` co dziś (decyzja 4)
- SARIF, reguła MC0003 → `shortDescription.text` „Creating an index”; `fullDescription.text` „Building an index on an existing table can block writes until the build finishes.”; `help.text` „How to fix it: https://github.com/Mefju08/Migration-Guard/blob/v0.6.0/docs/rules/MC0003.md” (decyzja 4)

## Opcje architektoniczne

Driver: dokładna lokalizacja bez Roslyn i bez parsowania SQL (`docs/SPEC.md` §2, §8), której awaria nie może zmienić wyniku analizy.

| Wariant | Opis | Koszt i ryzyko |
|---|---|---|
| Bez zmiany | Tylko nazwa migracji | Zerowy koszt; adnotacje w PR nie działają |
| A. Builder zapisujący miejsce wywołania i zapas z PDB (wybrany) | Linia każdej operacji | Mały. Loader wywołuje chronione `Up`, które jest kontraktem EF dla każdej migracji. Zapas obejmuje utratę ramki |
| B. Tylko pierwsza linia `Up` z PDB | Jedna lokalizacja na migrację | Najmniejszy. Wszystkie znaleziska wskazują to samo miejsce; w dużej migracji mało użyteczne |
| C. Analiza IL metody `Up` | Dopasowanie wywołań buildera do operacji po kolejności | Większy. Myli się przy pętlach, warunkach i metodach pomocniczych |
| D. Szukanie pliku `<id>.cs` w repozytorium | Bez PDB | Mały, ale zgaduje po konwencji nazw i nie daje linii |

Rekomendacja: A. Zapisuje ją ADR-005.

## Poza zakresem

- Opcja ręcznego wskazania katalogu źródeł w CLI — trzy kroki mapowania obejmują znane przypadki; dodać po zgłoszeniu, którego nie obejmują.
- Lokalizacja w liście „acknowledged” raportu tekstowego — zadanie mówi o wynikach; lista zostaje zwarta.
- `suppressions[].kind` równe `external`, choć atrybut jest w kodzie źródłowym — osobna drobna poprawka, niezwiązana z zadaniem.
- Edycja SQL Server w konfiguracji, wyjątek na jedną operację, akcja GitHub, format GitLab i komendy Azure DevOps — późniejsze etapy rozwoju.
- Parsowanie SQL i połączenie z bazą — `docs/SPEC.md` §8, ADR-001.
- Podpis autora paczek certyfikatem i SBOM wbudowany w paczkę — pierwsze wymaga płatnego certyfikatu, drugie opisuje decyzja 6.
- Aktualizacja pozostałych akcji i przypięcie ich do SHA — osobna poprawka, niezwiązana z punktami zadania.

## Weryfikacja

- `dotnet build MigrationGuard.sln -c Release` bez ostrzeżeń i `dotnet test MigrationGuard.sln -c Release` zielone, z liczbą przebiegów (punkt odniesienia: 538).
- e1 i e2: paczka zainstalowana lokalnie (`dotnet pack`, `dotnet tool install MigrationGuard.Tool --tool-path <tmp> --add-source <paczki>`) i uruchomiona na `MigrationGuard.Fixtures.dll` w tekście i w SARIF: linie `at:` zgodne z plikami, linia `Coverage:`, kody wyjścia z Przykładów.
- e2, odporność: to samo na kopii fixture'ów bez pliku PDB, z PDB wbudowanym, z buildu z `-p:ContinuousIntegrationBuild=true`, z podkatalogu repo i z `DOTNET_TieredCompilation=0`. Kod wyjścia i lista znalezisk muszą być identyczne; różni się tylko lokalizacja.
- e2, próba w GitHubie na początku etapu, na PR tego etapu z fixture'ami e2 (adnotacja wymaga linii z diffu):
  0. zanim zmieni się SARIF: wgranie pliku w dzisiejszej postaci, bez `physicalLocation`; dokładny błąd do Run log i ADR-005, treść ostrzeżenia według niego;
  1. po dodaniu `physicalLocation` zadanie wgrania jest zielone, a lista analiz code scanning (REST `code-scanning/analyses`) pokazuje analizę tego PR bez błędu;
  2. nowe znalezisko ma w PR adnotację na linii instrukcji w pliku migracji;
  3. lista alertów code scanning filtrowana numerem PR rozstrzyga, czy zaakceptowane znalezisko jest otwartym alertem, i wybiera wariant z decyzji 4;
  4. gdy GitHub odrzuci plik: najpierw usunąć `%SRCROOT%`, potem dodać `startColumn`, i powtórzyć;
  5. jednorazowe wgranie pliku, w którym obok zwykłych wyników jest jeden z adresem `file:///app/…` spoza repo; wynik wybiera wariant kroku 3 mapowania. Kroki 0 i 5 są tymczasowe i nie zostają w workflow;
  6. wynik każdej próby trafia do Run log i ADR-005.
- e3 na PR: zadanie CI zielone, w artefakcie cztery pliki SBOM. `MigrationGuard.Tool` wymienia `System.CommandLine`, a `MigrationGuard.Annotations` nie wymienia EF Core.
- e3, krok właściciela przed merge: włączyć prywatne zgłaszanie podatności (Settings → Security and quality → Advanced Security → Private vulnerability reporting). Bez tego odnośnik z `SECURITY.md` nie działa. To zmiana ustawień repozytorium, więc sesja implementacji jej nie robi bez wyraźnej zgody.
- Po tagu `v0.6.0`, przed publikacją szkicu Release, na plikach pobranych ze szkicu:
  1. `gh attestation verify MigrationGuard.Tool.0.6.0.nupkg -R Mefju08/Migration-Guard` → sukces, tak samo dla pozostałych `.nupkg` i `.snupkg`;
  2. to samo z `--predicate-type https://cyclonedx.org/bom` dla każdego `.nupkg` → sukces;
  3. `dotnet tool install MigrationGuard.Tool --version 0.6.0` z nuget.org i uruchomienie na fixture'ach.

## Ryzyka

- Kontrola „Code scanning results” może być czerwona na PR, który dodaje celowo zły fixture → `master` nie ma ochrony ani rulesetów, więc nie blokuje; zapisać to w opisie PR.
- Analiza jest wgrywana tylko z PR, bez analizy dla `master`; przeczytana dokumentacja nie opisuje tego wariantu → sprawdza próba w e2. Gdyby adnotacji nie było, wynik i powód zapisać w Run log i zgłosić, zamiast wgrywać analizę dla `master`.
- Loader wywołuje chronione `Up` przez refleksję → sygnatura jest kontraktem, który nadpisuje każda migracja; testy na EF 8, 10 i 11 to przypinają.
- Zapis śladu stosu dodaje koszt → w prototypie ok. 40 ms na 2000 operacji.
- Ścieżki maszyny budującej trafiają do SARIF dla plików, których nie da się dopasować → README o tym mówi.
- Milczenie MC0003 na SQL Server bez operacji online opiera się na udokumentowanym błędzie 1712, bez pomiaru na silniku → odnośnik i uwaga o edycji na stronie reguły.
- Atestacji, uprawnień i szkicu Release nie da się sprawdzić bez tagu → błąd w atestacji zatrzymuje wydanie przed pushem na nuget.org, więc nic niezatwierdzonego nie wychodzi. Błąd w szkicu Release nie cofa paczek; pliki są w artefakcie przebiegu.
- Nie sprawdzono, czy nuget.org zmienia także `.snupkg` → README obiecuje weryfikację tylko plików z GitHub Release.
- SBOM `MigrationGuard.Annotations` wymienia `NETStandard.Library` i `Microsoft.NETCore.Platforms`, choć paczka nie deklaruje zależności → to referencje kompilacji; README i `SECURITY.md` nie obiecują pustej listy.

## Run log

- 2026-12-21: plan napisany przez /spec w podsesji orkiestratora, na `master` `14449a3`. Pytań do właściciela nie było: rozstrzyga pełnomocnictwo z 2026-12-21. Błędy z punktów 1–3 odtworzone w obu trybach, wersje Npgsql 8.0.11, 10.0.3, 10.0.4 i 11.0.0 porównane na uruchomieniu, mechanizm lokalizacji sprawdzony prototypem, SBOM próbnym przebiegiem CycloneDX 6.3.2 na czterech projektach.
- 2026-12-21: `claims-checker` sprawdził 18 twierdzeń ze „Stanu obecnego” i decyzji: 14 potwierdzonych; zakres trzech (MC0003, MC0018, MC0010) doprecyzowany; adres predykatu CycloneDX potwierdzony osobno w kodzie `actions/attest`. Przy okazji doszła decyzja o `partialFingerprints`.
- 2026-12-21: recenzja `plan-reviewer`, 13 uwag, wszystkie rozstrzygnięte. Dwie przyjęte w zmienionej postaci: (a) błąd edycji SQL Server sprawdzony od razu w dokumentacji (1712), więc MC0003 milczy, a niepotwierdzone wprost połączenie z `ONLINE = ON` dostaje na stronie reguły znacznik „TODO: verify”; (b) notatka w raporcie o `--idempotent` odrzucona na rzecz dokumentacji, bo pojawiałaby się przy każdym poprawnie zbudowanym indeksie.
- 2026-12-21: przepływ zapisany w tym pliku jako Mermaid zamiast osobnej strony, żeby sesja implementacji miała wszystko w jednym miejscu.
- 2026-12-21: składni diagramu Mermaid nie sprawdzono żadnym narzędziem. Diagram tylko ilustruje plan; w razie różnicy obowiązuje tekst.
- 2026-12-21: właściciel nie oglądał tego planu. Sesja `/spec` uznała go za gotowy na podstawie jego ogólnego pełnomocnictwa z tego dnia; osobnej akceptacji nie było.
