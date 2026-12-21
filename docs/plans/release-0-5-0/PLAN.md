# Wydanie 0.5.0: baseline względem refu gita w CLI, własne reguły w `MigrationCheck.Assert`, cichsze MC0010

Zadanie: wersja 0.5 MigrationGuard — (1) baseline względem gałęzi lub commita gita w CLI `dotnet migration-check` (odpowiednik `--baseline origin/main`), żeby wdrożenie w istniejącym projekcie nie wymagało oznaczania starych migracji; (2) możliwość dołożenia reguły projektu do zestawu domyślnego w `MigrationCheck.Assert` (`MigrationGuard.Testing`); (3) cichsze MC0010, żeby raport nie zaśmiecał się przy migracjach z surowym SQL · Zadanie finansowe: nie

Plan nie zmienia kodów wyjścia 0/1/2 ani istniejących opcji CLI i kluczy `migrationguard.json`. Z istniejących członków publicznego API zmienia jeden: `MigrationGuardOptions.Severity` (a przez nią `Disable`) przyjmuje także identyfikatory dodanych reguł; moment wyjątku dla nieznanego identyfikatora zostaje bez zmian. Dodaje jedną flagę CLI, metodę `MigrationGuardOptions.AddRule` i właściwość `MigrationGuardConfiguration.Rules` oraz zmienia liczbę i treść znalezisk MC0010.

## Stan obecny

Sprawdzone 2026-12-21 w kodzie na commicie `9f5b432`.

**Baseline i wykrywanie migracji**
- Identyfikator migracji pochodzi z atrybutu `[Migration]` odczytanego bez tworzenia instancji; nazwa klasy jest tylko zapasem — `src/MigrationGuard.Core/MigrationLoader.cs:70-74`.
- Baseline to plik JSON z identyfikatorami, ustawiany kluczem `baseline` w `migrationguard.json` — `src/MigrationGuard.Core/Configuration/ConfigFileDto.cs:11`, `README.md:315`.
- CLI wczytuje baseline przed analizą — `src/MigrationGuard.Tool/ToolRunner.cs:111-122`.
- Migracji z baseline CLI nie instancjonuje. Trafiają do silnika jako puste `MigrationInfo` i liczą się do `BaselinedMigrationCount` — `ToolRunner.cs:123-136`, `src/MigrationGuard.Core/Engine/MigrationAnalyzer.cs:59-63`.
- Tryb testowy robi to samo — `src/MigrationGuard.Testing/MigrationCheck.cs:63-85`.
- `[SafeToRun]` wycisza pojedynczą regułę na pojedynczej migracji (`MigrationInfo.IsSuppressed`, `MigrationAnalyzer.cs:72-76`). Nie dotyczy wyboru migracji do analizy.
- W kodzie, w ADR-001/002/003 i w `docs/NOTES.md` nie ma żadnego użycia gita w działaniu narzędzia — sprawdzone grepem. Git występuje tylko w kontekście SourceLink i workflowów.
- CLI ma opcje `--assembly --context --config --format --write-baseline` — `src/MigrationGuard.Tool/Program.cs`, `README.md:189-196`. `--write-baseline` kończy przebieg przed analizą — `ToolRunner.cs:96-109`.
- Wszystkie błędy narzędzia kończą się kodem 2 z komunikatem `migration-check error:` na stderr — `ToolRunner.cs:308-312`. Przy kodzie 2 SARIF nie powstaje — `README.md:290-291`.
- Notatki raportu (`AnalysisOptions.Notes`) renderują się w raporcie tekstowym i jako notyfikacje `note` w SARIF — `src/MigrationGuard.Core/Engine/AnalysisOptions.cs:21`, `src/MigrationGuard.Tool/SarifReport.cs:40-41`, `:77`.
- Przykład CI w README używa `actions/checkout@v4` bez `fetch-depth`, czyli płytkiego klonu jednego commita — `README.md:262`. Własne workflowy repo mają `fetch-depth: 0` — `.github/workflows/ci.yml:17`.
- Testy narzędzia wołają `ToolRunner.Run` w procesie — `tests/MigrationGuard.Tool.Tests/ToolIntegrationTests.cs:48`. Wzorzec procesu zewnętrznego z limitem czasu i zabiciem drzewa procesów jest w `tests/MigrationGuard.Tool.Tests/RuntimeSelectionTests.cs:35-60`.

**Własne reguły**
- `MigrationCheck.Analyze` zawsze używa `MigrationAnalyzer.CreateDefault()` — `MigrationCheck.cs:87-88`.
- `MigrationAnalyzer` ma publiczny konstruktor przyjmujący dowolne reguły i publiczne `DefaultRules()` — `MigrationAnalyzer.cs:12-22`.
- Publiczne są `IMigrationRule`, `MigrationInfo`, `AnalysisContext`, `Diagnostic`, `Severity`, `SafeToRunSuppression`, `ProviderProfile` i `MigrationGuardConfiguration` — `src/MigrationGuard.Core/IMigrationRule.cs:8`, `MigrationInfo.cs:10`, `AnalysisContext.cs:8`, `Diagnostic.cs:13`, `Severity.cs:13`, `SafeToRunSuppression.cs:6`, `Providers/ProviderProfile.cs:9`, `Configuration/MigrationGuardConfiguration.cs:8`.
- Reguła użytkownika nie potrzebuje więc żadnego nowego publicznego typu.
- Klasy reguł i `Ops` są `internal` od 0.1.1 (z 40 do 22 publicznych typów). Uzasadnienie: zmiana internal→public jest niełamiąca, odwrotna łamie — `docs/NOTES.md:387-389`.
- Core udostępnia typy wewnętrzne tylko `MigrationGuard.Core.Tests`, a nie pakietowi Testing — `src/MigrationGuard.Core/MigrationGuard.Core.csproj:16`.
- `MigrationGuardOptions.Severity` (a przez nią `Disable`) od razu odrzuca identyfikator spoza `RuleIds.All` wyjątkiem `ArgumentException` — `src/MigrationGuard.Core/Configuration/MigrationGuardOptions.cs:42-50`.
- `ConfigLoader` robi to samo dla `migrationguard.json` — `src/MigrationGuard.Core/Configuration/ConfigLoader.cs:80-81`.
- README zapewnia, że nadpisania poziomów działają na własnych regułach „exactly as on the built-in ones” — `README.md:434-435`. Przez `MigrationGuardOptions` to dziś nieprawda: `o.Severity("APP0001", …)` rzuca. Przez `AnalysisOptions` podane wprost działa — `tests/MigrationGuard.Testing.Tests/CustomRuleTests.cs:82`.
- `MigrationGuardOptions.Build()` robi migawkę do `MigrationGuardConfiguration` — `MigrationGuardOptions.cs:59-65`. `WithProvider` kopiuje wszystkie pola konfiguracji — `MigrationGuardConfiguration.cs:31-37`.
- Silnik nie łapie wyjątków reguł. W trybie testowym wyjątek reguły wychodzi z `Assert` bez zmian — `MigrationAnalyzer.cs:65-70, brak try wokół `rule.Analyze``. W CLI zamienia się na kod 2 — `ToolRunner.cs:170-175`.
- Raport tekstowy nie zakłada, że identyfikator jest wbudowany. Linię `docs:` wypisuje tylko przy niepustym `DocsLink` — `src/MigrationGuard.Core/DiagnosticFormatter.cs:49-50`.

**MC0010**
- `RawSqlRule` zgłasza jedno znalezisko Info na każdą `SqlOperation` w `Up`. Wskazówka o `CREATE INDEX` bez `CONCURRENTLY` to `Contains` na całym tekście — `src/MigrationGuard.Core/Rules/RawSqlRule.cs:14-31`, `Rules/Ops.cs:214-215`.
- Bezpieczne alternatywy innych reguł każą użyć `migrationBuilder.Sql(...)`, więc zastosowanie rady samo wywołuje MC0010:
  - MC0003 (PostgreSQL) zaleca `CREATE INDEX CONCURRENTLY` — `src/MigrationGuard.Core/Providers/PostgreSqlProfile.cs:29-30`;
  - MC0018 (PostgreSQL) zaleca `DROP INDEX CONCURRENTLY` — `PostgreSqlProfile.cs:41-42`;
  - MC0008 zaleca `SET lock_timeout = '5s'` (PostgreSQL, `PostgreSqlProfile.cs:134`), `SET LOCK_TIMEOUT 5000` (SQL Server, `SqlServerProfile.cs:73`) albo `SET SESSION lock_wait_timeout = 5` (MySQL, `MySqlProfile.cs:105`).
- MC0008 uznaje migrację za ustawiającą timeout, gdy jakakolwiek `SqlOperation` wspomina `lock_timeout` lub `lock_wait_timeout` — `src/MigrationGuard.Core/Rules/LockTimeoutRule.cs:24`.
- Podział SQL na instrukcje poza literałami, dolar-cytatami i komentarzami już istnieje (`Ops.SplitStatements`, `Ops.SkipLeadingComments`, prywatne). Korzystają z niego MC0007/MC0009 przez `Ops.StartsStatement` — `Ops.cs:68-82`, `:90`, `:151`.
- SPEC ogranicza skan MC0010 do `Contains`: „MC0010's text scan is a `Contains` check, max” — `docs/SPEC.md:253`.
- Strona reguły zaleca wyciszenie przez `[SafeToRun("MC0010", …)]` — `docs/rules/MC0010.md:23`.
- Test end-to-end przypina MC0010 na `AddOrderSummaryWithBackfill`, gdzie jest jeden `Sql("UPDATE …")` — `tests/MigrationGuard.Testing.Tests/MigrationCheckEndToEndTests.cs:47`, `tests/MigrationGuard.Fixtures/Migrations/20260717063332_AddOrderSummaryWithBackfill.cs:21-22`.
- Przykładowe wyjście w README pokazuje linię MC0010 — `README.md:210`.

**Wersja i rynek**
- Wersja w repo to 0.4.0 — `Directory.Build.props:17`.
- README konkurencyjnego `KeelMatrix.EfGuard` 0.1.1 na nuget.org pokazuje `efguard check --baseline origin/main`. Nie opisuje, jak wyznacza nowe migracje. Kod 2 obejmuje u niego „baseline … error” (strona pakietu, odczyt 2026-12-21).

## Decyzje

- **„Nowa” migracja przy baseline z gita** to migracja z assembly, której identyfikatora nie ma w żadnym atrybucie `[Migration("…")]` w plikach `.cs` drzewa wskazanego refu. Tekst czyta się z historii gita, bez checkoutu.
  - Migracje przyniesione z gałęzi bazowej przez merge liczą się jako znane.
  - Zmieniona treść starej migracji nie jest analizowana.
  - Źródło: decyzja usera 2026-12-21 („Przyjmuję wszystkie (Recommended)”, pozycja 1).
- **Kontrakt CLI:** nowa flaga `--baseline-ref <ref>`, tylko w CLI. Nie ma klucza w `migrationguard.json` ani opcji w trybie testowym.
  - Migracje znane z refu dołączają do baseline z pliku (suma zbiorów) i liczą się jako „baselined”.
  - Raport tekstowy i SARIF dostają jedną notatkę.
  - Brak gita, katalog poza repozytorium albo ref nierozwiązywalny lokalnie kończy się kodem 2 z podpowiedzią.
  - Ref rozwiązany do tego samego commita co HEAD (np. push na gałąź bazową) jest dozwolony: wszystkie migracje pominięte, kod 0, liczniki i notatka widoczne; README mówi, że flaga służy pull requestom — źródło: decyzja usera 2026-12-21 („Akceptować, kod 0 (Recommended)”).
  - Źródło: decyzja usera 2026-12-21 (pozycja 2).
- **Tryb testowy (`MigrationCheck`)** nie dostaje baseline z gita i zostaje przy baseline z pliku. Źródło: treść zadania („Baseline względem gałęzi gita w CLI”).
- **Własne reguły:** metoda `MigrationGuardOptions.AddRule(IMigrationRule rule)`, płynna jak `Severity` i `Disable` (zwraca `this`). Nie powstaje żaden nowy publiczny typ. Źródło: decyzja usera 2026-12-21 (pozycja 3).
- **Walidacja identyfikatorów własnych reguł:**
  - zdublowany identyfikator albo identyfikator zajęty przez regułę wbudowaną daje `ArgumentException`;
  - identyfikator w postaci `MC` plus cztery cyfry jest zarezerwowany i daje `ArgumentException`, także gdy takiej reguły wbudowanej jeszcze nie ma;
  - identyfikator `null`, pusty albo z samych białych znaków daje `ArgumentException` przy `AddRule` (źródło: konwencja `ThrowIfNullOrWhiteSpace`, `MigrationGuardOptions.cs:44`);
  - `Severity` i `Disable` przyjmują identyfikatory dodanych reguł.
  - Źródło: decyzja usera 2026-12-21 (pozycja 3).
- **MC0010** zgłasza co najwyżej jedno znalezisko Info na migrację, z liczbą operacji surowego SQL, których narzędzie nie rozpoznało. `SqlOperation`, której każda instrukcja to rada samego narzędzia, nie jest liczona. Migracja zawierająca tylko takie operacje nie dostaje MC0010. Identyfikator `MC0010` i poziom Info zostają. Źródło: decyzja usera 2026-12-21 (pozycja 4).
- **Rozpoznawane instrukcje** to zamknięta lista form z bezpiecznych alternatyw MC0003, MC0008 i MC0018, rozpoznawalnych po początku instrukcji. Każda instrukcja jest sprawdzana od początku, po pominięciu komentarzy, bez rozróżniania wielkości liter:
  - `SET` z opcjonalnym `SESSION` albo `LOCAL`, a dalej `lock_timeout` lub `lock_wait_timeout`;
  - `CREATE INDEX CONCURRENTLY` i `CREATE UNIQUE INDEX CONCURRENTLY` — tylko w `SqlOperation` z `SuppressTransaction`, bo tak brzmi rada, a `CONCURRENTLY` w transakcji kończy się błędem PostgreSQL (`PostgreSqlProfile.cs:29-30`);
  - `DROP INDEX CONCURRENTLY` — z tym samym warunkiem (`PostgreSqlProfile.cs:41-42`).
  - Rady MC0004, MC0005, MC0006, MC0012 i MC0015 też prowadzą do surowego SQL (`ALTER TABLE … NOT VALID` / `VALIDATE CONSTRAINT`, `ADD CONSTRAINT … USING INDEX`, `WITH (ONLINE = ON)` — `PostgreSqlProfile.cs:53-54`, `:129-130`, `:154-155`, `:189-191`, `SqlServerProfile.cs:49`), ale nie są rozpoznawalne po początku instrukcji bez parsowania (SPEC §8), więc nadal dają MC0010.
  - Fragmenty puste po pominięciu białych znaków i komentarzy (np. reszta po końcowym `;`) są ignorowane. Operacja nie jest liczona, gdy ma co najmniej jeden niepusty fragment i wszystkie niepuste fragmenty są rozpoznane.
  - Źródło: decyzja usera 2026-12-21 (pozycja 4; „SET lock_timeout…, CREATE/DROP INDEX CONCURRENTLY”) oraz teksty rad (`PostgreSqlProfile.cs:29-30`, `:41-42`, `:134`, `SqlServerProfile.cs:73`, `MySqlProfile.cs:105`).
- **`docs/SPEC.md:253`** dostaje poprawkę: MC0010 rozpoznaje początek instrukcji tym samym skanem co MC0007/MC0009 i nadal nie parsuje SQL. Źródło: decyzja usera 2026-12-21 (pozycja 4, opcja zawierała „Poprawka SPEC §8 linia 253”).
- **Zmiana MC0010 to nie breaking change konfiguracji** (wniosek z kodu):
  - `severity: {"MC0010": …}`, `o.Severity("MC0010", …)`, `o.Disable("MC0010")` i `[SafeToRun("MC0010", …)]` działają bez zmian, bo silnik kluczuje je po identyfikatorze (`MigrationAnalyzer.cs:72-80`).
  - Zmienia się liczba znalezisk, w tym wyników SARIF, i treść komunikatu.
  - Użytkownik z MC0010 podniesionym do Error przestaje dostawać błąd za rozpoznane instrukcje. Opisuje to notatka wydania.
  - Źródło: wniosek z `MigrationAnalyzer.cs`, przekazany userowi w pytaniu 2026-12-21.
- **Rozpoznanie refu** idzie przez `git rev-parse --verify --quiet <ref>^{commit}`, a przeszukanie drzewa przez `git grep` po rozwiązanym SHA. Ref zaczynający się od `-` jest odrzucany kodem 2 przed uruchomieniem gita, więc `--end-of-options` nie jest potrzebne. Źródło: wybór planu — bezpieczeństwo. Ref podany jako opcja gita mógłby uruchomić polecenie (np. `--open-files-in-pager=`), a wartość flagi w CI pochodzi z konfiguracji pipeline'u.
- **Git działa w bieżącym katalogu roboczym procesu**, tak jak sam git i narzędzia CI uruchamiane z katalogu checkoutu. Nie działa w katalogu `--assembly`. Źródło: wybór planu — wynik `dotnet publish` albo pobrany artefakt bywa poza repozytorium. README dokumentuje to zachowanie.
- **Przeszukiwane jest całe drzewo refu** (pathspec od korzenia repozytorium, `:(top)`), także gdy narzędzie działa z podkatalogu. Źródło: decyzja usera 2026-12-21 (pozycja 1, „drzewo refu”).
- **Błędy gita mają trzy komunikaty:** brak pliku wykonywalnego → `--baseline-ref requires git on PATH`; kod 1 z `rev-parse` → `git ref '<ref>' could not be resolved` z podpowiedzią o `fetch-depth: 0` i `git fetch`; każdy inny niezerowy kod (np. 128: katalog poza repozytorium, `safe.directory`) → `git failed (exit N): <stderr gita>`. Wszystkie kończą się kodem 2. Źródło: decyzja usera 2026-12-21 (błędy gita → kod 2); podział to wybór planu — komunikat nie może zgadywać przyczyny, której nie odróżnia kod wyjścia.
- **Pusta wartość `--baseline-ref`** (`""` albo same białe znaki, np. z pustej zmiennej CI) → kod 2 z komunikatem `--baseline-ref requires a non-empty git ref`. Źródło: zasada „głośny błąd” (`ConfigLoader.cs:22-24`); parser przepuszcza pusty tekst (`Program.cs:55-60`).
- **Proces gita ma limit czasu 2 minuty.** Po przekroczeniu narzędzie zabija drzewo procesów i kończy się kodem 2. Źródło: wybór planu — zawieszony proces nie może blokować CI. Wartość jak we wzorcu procesu w `RuntimeSelectionTests.cs:49`. Operacje są lokalne i nie łączą się z siecią.
- **`--baseline-ref` razem z `--write-baseline`** kończy się kodem 2 z komunikatem o wykluczających się opcjach. Źródło: wybór planu — zasada projektu „głośny błąd zamiast cichego zignorowania” (`ConfigLoader.cs:22-24`, `MigrationGuardOptions.cs:40-41`). Dziś `--write-baseline` kończy przebieg przed analizą, więc flaga przepadłaby po cichu.
- **Notatka w raporcie** ma postać `N migration(s) present on <ref> (<krótki SHA>) were skipped (--baseline-ref).`, gdzie `<ref>` to tekst podany przez użytkownika. Pojawia się zawsze przy `--baseline-ref`, także przy N = 0, żeby było widać, że flaga zadziałała. N to liczba migracji z assembly, których identyfikator jest w zbiorze z refu, niezależnie od baseline z pliku. Źródło: decyzja usera 2026-12-21 (pozycja 2, „jedna notatka w raporcie”); treść komunikatu to wybór planu w konwencji istniejących notatek po angielsku (`MigrationAnalyzer.cs:88-91`).
- **Reguły dodane przez `AddRule` trafiają do migawki jako publiczna właściwość `MigrationGuardConfiguration.Rules` z publicznym tylko odczytem, ustawiana wewnętrznie w `Build()`** (domyślnie pusta). `MigrationCheck` dokłada je do `MigrationAnalyzer.DefaultRules()`.
  - Źródło: decyzja usera 2026-12-21 („Configuration.Rules (Recommended)”).
  - Pakiet Testing nie widzi typów wewnętrznych Core. Dodanie `InternalsVisibleTo` sprzęgłoby dwa pakiety NuGet wersjonowane osobno: Testing zależy od Core w zakresie „≥”.
  - `MigrationGuardConfiguration` jest już migawką przekazywaną konsumentom (`MigrationGuardOptions.cs:6-8`).
- **`Severity` i `Disable` sprawdzają identyfikator od razu, jak dziś**, i przyjmują reguły wbudowane oraz już dodane. `AddRule` musi więc być wywołane przed `Severity` dla tej reguły; komunikat wyjątku wymienia identyfikatory wbudowane i dodane oraz podpowiada, że `AddRule` trzeba wywołać wcześniej.
  - Źródło: decyzja usera 2026-12-21 („Od razu w Severity (Recommended)”). Udokumentowany moment wyjątku (`MigrationGuardOptions.cs:40-47`), przypięty testem `tests/MigrationGuard.Core.Tests/MigrationGuardOptionsTests.cs:28-35`, i ochrona w `WriteBaseline` (bez `Build()`, `MigrationCheck.cs:106-110`) zostają bez zmian.
- **Wyjątek rzucony przez regułę użytkownika wychodzi z `Assert` i `Analyze` bez zmian.** Źródło: obecne zachowanie silnika (`MigrationAnalyzer.cs:65-70, brak try wokół `rule.Analyze``); plan go nie zmienia.
- **CLI nie przyjmuje własnych reguł.** Źródło: treść zadania (funkcja 2 dotyczy `MigrationCheck.Assert`).
- **Wersja 0.5.0.** README pokazuje odnośniki `/blob/v0.5.0/`. Źródło: treść zadania („wersja 0.5”) i konwencja z planu 0.4.0.
- **README, ADR, strony reguł i komunikaty po angielsku, wpis w `docs/NOTES.md` po polsku.** Źródło: wybór planu — konwencja istniejących plików (plan 0.4.0, decyzja o języku).
- **Baseline z gita dostaje nowy ADR-004.** Źródło: wybór planu — narzędzie zyskuje zależność od zewnętrznego programu `git` i nowy kontrakt CLI, a to decyzja trudna do odwrócenia (`/spec` krok 4).

## Opcje architektoniczne

Driver: CLI czyta skompilowane assembly, a „nowość” migracji to fakt z historii źródeł. Trzeba je połączyć tak, żeby wynik niepewny kończył się analizą albo kodem 2, nigdy pominięciem (ADR-002, fail-safe).

| Wariant | Opis | Koszt i ryzyko |
|---|---|---|
| Bez zmiany | Tylko baseline z pliku (`--write-baseline`) | Zerowy koszt. Plik trzeba wygenerować i utrzymywać w repo; nie odpowiada na cel zadania. |
| A. Proces `git` + identyfikatory z drzewa refu (wybrany) | `git rev-parse` i `git grep` po `[Migration("…")]` w drzewie refu | Mały. Zależność od programu `git` w PATH i pełnej historii refu w CI; błędy kończą się kodem 2. Odwracalne: flaga jest addytywna. |
| B. Biblioteka gita w procesie (np. LibGit2Sharp) | Odczyt drzewa bez procesu zewnętrznego | Średni. Natywne binaria w pakiecie narzędzia, sprzeczne z „No dependencies beyond …” (`docs/SPEC.md:249-251`). |
| C. Drugie assembly zbudowane z refu | Narzędzie porównuje identyfikatory dwóch assembly, bez gita | Średni dla użytkownika: CI buduje projekt dwukrotnie. Odrzucone decyzją usera 2026-12-21. |

## Zmiany

**Baseline z gita (CLI)**
- Nowa flaga `--baseline-ref <ref>` z opisem w pomocy — `src/MigrationGuard.Tool/Program.cs`, `src/MigrationGuard.Tool/RunOptions.cs`.
- `RunOptions` dostaje katalog roboczy dla gita, wewnętrzny, domyślnie bieżący katalog procesu. Testy podają katalog tymczasowego repozytorium bez zmiany katalogu procesu testowego — `src/MigrationGuard.Tool/RunOptions.cs`.
- Odczyt zbioru identyfikatorów z refu, wydzielony z `ToolRunner`:
  - walidacja refu (pusty, zaczynający się od `-`), potem `git rev-parse --verify --quiet <ref>^{commit}`;
  - potem `git grep -h -o -I -E --no-color` po SHA z pathspec `:(top)*.cs`, wypisujący całe dopasowanie atrybutu `[Migration("…")]` (także `MigrationAttribute` i nazwa z przestrzenią nazw); identyfikator wyciąga w C# to samo wyrażenie regularne, bez zależności od PCRE w gicie;
  - kod wyjścia 1 z `git grep` oznacza zbiór pusty, a nie błąd;
  - stdout i stderr czytane równolegle, limit czasu 2 minuty;
  - nowy plik w `src/MigrationGuard.Tool/`.
- `ToolRunner` wylicza zbiór z refu przed instancjonowaniem migracji (obok `ToolRunner.cs:111-122`), sumuje go z baseline z pliku, dodaje notatkę do `config.CreateOptions(...)` i każdy błąd gita zamienia na kod 2 przez `Fail` — `src/MigrationGuard.Tool/ToolRunner.cs`.
- Przy `--write-baseline` razem z `--baseline-ref` oraz przy pustej wartości flagi kod 2 — `src/MigrationGuard.Tool/ToolRunner.cs`.
- ADR-004 „Baseline from a git ref”: kontekst, warianty z tabeli wyżej, decyzja, konsekwencje (fail-safe, `fetch-depth: 0`, katalog roboczy, ochrona przed refem jako opcją) — `docs/adr/ADR-004-git-baseline.md`.

**Własne reguły (Testing)**
- `MigrationGuardOptions.AddRule(IMigrationRule rule)`:
  - `null` daje `ArgumentNullException`;
  - `Id` pusty, duplikat, identyfikator wbudowany albo zarezerwowany `MC` plus cztery cyfry daje `ArgumentException`, od razu przy wywołaniu.
  - `Severity` i `Disable` od razu sprawdzają identyfikator wśród reguł wbudowanych i już dodanych; komunikat podpowiada `AddRule` przed `Severity`. To świadoma zmiana kontraktu `Severity`: identyfikator dodanej reguły przestaje być błędem; dotychczasowe przypadki (literówka w identyfikatorze wbudowanym) rzucają jak dziś.
  - `Build()` przenosi reguły do migawki.
  - `src/MigrationGuard.Core/Configuration/MigrationGuardOptions.cs`.
- `MigrationGuardConfiguration.Rules`: publiczny tylko odczyt, ustawiana wewnętrznie, domyślnie pusta. `WithProvider` ją kopiuje. `ConfigLoader` jej nie wypełnia, więc CLI działa jak dotąd — `src/MigrationGuard.Core/Configuration/MigrationGuardConfiguration.cs`.
- `MigrationCheck.Analyze` buduje analizator z `DefaultRules()` i `config.Rules` zamiast `CreateDefault()` — `src/MigrationGuard.Testing/MigrationCheck.cs`.
- Komentarz w `ToolRunner.cs:172-174` mówi o „user-supplied” regule, której CLI nie przyjmuje. Komentarz zostaje zawężony do wyjątku z dowolnej reguły — `src/MigrationGuard.Tool/ToolRunner.cs`.

**MC0010**
- `RawSqlRule`:
  - zlicza `SqlOperation` z `Up`, pomijając te, które mają co najmniej jeden niepusty fragment i wszystkie niepuste fragmenty rozpoznane (formy `CONCURRENTLY` tylko przy `SuppressTransaction`);
  - przy liczbie > 0 zgłasza jedno znalezisko o treści `Raw SQL that MigrationGuard cannot analyze ({N} operation(s)) — review it manually; this migration was not fully checked.` (treść to wybór planu: dotychczasowy komunikat `RawSqlRule.cs:21` z liczbą operacji, której wymaga decyzja usera 2026-12-21);
  - wskazówkę ` Hint: the SQL appears to CREATE INDEX without CONCURRENTLY.` dopisuje na końcu, gdy dotyczy którejkolwiek z liczonych operacji (dotychczasowy tekst, `RawSqlRule.cs:21-23`);
  - świadomie zmieniane kontrakty z obecnych testów: `CREATE INDEX CONCURRENTLY …` z `SuppressTransaction` przestaje dawać MC0010 (dziś `Assert.Single`, `tests/MigrationGuard.Core.Tests/RawSqlRuleTests.cs:41-49`), a bez flagi nadal daje;
  - `src/MigrationGuard.Core/Rules/RawSqlRule.cs`.
- Rozpoznawanie instrukcji rady korzysta z istniejącego podziału na instrukcje (`SplitStatements`, `SkipLeadingComments`) — `src/MigrationGuard.Core/Rules/Ops.cs`.
- Strona reguły opisuje jedno znalezisko na migrację, listę rozpoznawanych instrukcji i powód (rady MC0003, MC0008, MC0018) — `docs/rules/MC0010.md`.
- Poprawka SPEC: MC0010 rozpoznaje początek instrukcji tym samym skanem co MC0007/MC0009, bez parsowania — `docs/SPEC.md:253`.

**Dokumentacja i wersja**
- README:
  - wiersz `--baseline-ref` w tabeli opcji, z katalogiem roboczym i wymaganiem historii refu;
  - w sekcji „Adopting on an existing project” akapit o baseline z gita jako alternatywie dla pliku w CI;
  - przykład CI z `fetch-depth: 0`, krokiem z `if: github.event_name == 'pull_request'` i refem przekazanym przez `env:` (`BASE_REF: ${{ github.base_ref }}`, w skrypcie `origin/$BASE_REF`), zgodnie z zaleceniem GitHuba, by nie wstawiać wyrażeń wprost do `run:`;
  - informacja, że `o.AddRule` wymaga `MigrationGuard.Testing` ≥ 0.5.0;
  - sekcja „Writing your own rule” oparta na `o.AddRule(...)`, z `o.Severity` i `[SafeToRun]` na własnej regule; ręczne składanie silnika zostaje jako wariant dla trybu bez `MigrationCheck`;
  - zdanie o rezerwacji prefiksu `MC`;
  - opis MC0010 w przykładowym wyjściu i w sekcji „How it works” zgodny z nowym zachowaniem;
  - odnośniki `/blob/v0.4.0/` → `/blob/v0.5.0/`;
  - `README.md`.
- Wersja 0.5.0 — `Directory.Build.props`.
- Wpis o wydaniu 0.5.0 w `docs/NOTES.md`: decyzje z tego planu, zmiana MC0010 z uwagą dla użytkowników z MC0010 na poziomie Error i nieaktualne zdanie z `NOTES.md:212-213` sprostowane nowym wpisem.

## Edge cases

**Baseline z gita**
- Ref nie istnieje lokalnie, np. płytki klon z domyślnego `actions/checkout` → kod 2, komunikat `git ref '<ref>' could not be resolved` i podpowiedź o `fetch-depth: 0` oraz `git fetch` — źródło: decyzja usera 2026-12-21 (błąd refu → kod 2); `README.md:262`.
- `git` nie jest w PATH → kod 2 z komunikatem, że `--baseline-ref` wymaga gita — źródło: decyzja usera 2026-12-21.
- Bieżący katalog nie należy do repozytorium → `git rev-parse` kończy się kodem 128, narzędzie kodem 2 z `git failed (exit 128): <stderr gita>`; stderr gita („not a git repository”) wskazuje przyczynę — źródło: decyzja usera 2026-12-21; wybór planu (komunikat nie zgaduje przyczyny).
- Ref zaczyna się od `-` → kod 2 bez uruchamiania gita — źródło: wybór planu (bezpieczeństwo).
- Pusta wartość flagi (`--baseline-ref ""`, pusta zmienna CI) → kod 2, `--baseline-ref requires a non-empty git ref` — źródło: zasada „głośny błąd” (`ConfigLoader.cs:22-24`); parser przepuszcza pusty tekst (`Program.cs:55-60`).
- Ref rozwiązany do HEAD (push na gałąź bazową z `origin/main`) → kod 0, `0` przeanalizowanych, notatka z liczbą pominiętych — źródło: decyzja usera 2026-12-21.
- Narzędzie uruchomione z podkatalogu repozytorium → przeszukiwane całe drzewo refu — źródło: decyzja usera 2026-12-21 („drzewo refu”).
- Git w kontenerze CI odmawia przez `safe.directory` (kod 128) → kod 2, `git failed (exit 128): <stderr gita>` — źródło: wybór planu (komunikat nie zgaduje przyczyny).
- `git grep` nie znajduje żadnego atrybutu w refie (ref sprzed pierwszej migracji) → zbiór pusty, analizowane są wszystkie migracje, bez błędu — źródło: decyzja usera 2026-12-21 (definicja „nowej”).
- Wszystkie migracje z assembly są w refie (PR bez migracji) → kod 0 albo zgodny z pozostałymi znaleziskami, `0` przeanalizowanych, notatka z liczbą pominiętych — źródło: decyzja usera 2026-12-21; liczniki już widoczne w raporcie (`README.md:154-155`).
- Gałąź bazowa przesunęła się, a jej nowe migracje zostały wmergowane do gałęzi → są w drzewie refu, więc pominięte — źródło: decyzja usera 2026-12-21.
- Stara migracja edytowana na gałęzi → pominięta. ADR-004 i README opisują to ograniczenie — źródło: decyzja usera 2026-12-21.
- Migracja dodana na gałęzi, ale niezacommitowana → nie ma jej w refie, więc jest analizowana — źródło: definicja „nowej” (porównanie z refem, nie z drzewem roboczym).
- Repozytorium z kilkoma kontekstami → zbiór z refu zawiera identyfikatory wszystkich kontekstów. Nadmiar nie ma znaczenia, bo filtrowane są tylko migracje analizowanego kontekstu — źródło: wniosek z `ToolRunner.cs:128-136` (sprawdzanie przynależności do zbioru).
- Zakomentowany atrybut `[Migration("…")]` w refie → identyfikator liczony jako znany. Szkodzi tylko wtedy, gdy migracja z tym samym znacznikiem czasu powstanie na gałęzi, co jest praktycznie niemożliwe — źródło: wybór planu (brak parsowania C#, SPEC §8).
- Identyfikator w refie różni się od tego w assembly tylko wielkością liter → traktowany jako znany, zgodnie z porównaniem bez rozróżniania wielkości liter w baseline — źródło: `AnalysisOptions.cs:14-15`.
- Migracja z baseline z gita ma nierozwiązywalne zależności → nie jest instancjonowana, więc nie wymusza kodu 2 — źródło: decyzja usera 2026-12-21 („suma z baseline”) i obecne zachowanie baseline (`ToolRunner.cs:123-136`).
- Git przekracza 2 minuty → zabicie drzewa procesów, kod 2 — źródło: wybór planu.
- `--format sarif` i błąd gita → kod 2, komunikat na stderr, brak SARIF — źródło: istniejące zachowanie kodu 2 (`README.md:290-291`).
- `--baseline-ref` z `--write-baseline` → kod 2 — źródło: wybór planu (głośny błąd).

**Własne reguły**
- `o.AddRule(null)` → `ArgumentNullException` — źródło: wybór planu (konwencja `ThrowIfNull` w Core, np. `MigrationAnalyzer.cs:14`).
- Reguła o `Id` null, pustym albo z białych znaków → `ArgumentException` przy `AddRule` — źródło: konwencja `ThrowIfNullOrWhiteSpace` (`MigrationGuardOptions.cs:44`).
- Reguła o identyfikatorze `MC0003` albo `mc0019` → `ArgumentException` — źródło: decyzja usera 2026-12-21; porównanie bez rozróżniania wielkości liter jak w `RuleIds.All` (`RuleIds.cs:27`).
- Dwie reguły o tym samym identyfikatorze, także różniące się wielkością liter → `ArgumentException` — źródło: decyzja usera 2026-12-21.
- `o.Severity("APP0001", …)` przed `o.AddRule(regułaAPP0001)` → `ArgumentException` z podpowiedzią, by wywołać `AddRule` wcześniej — źródło: decyzja usera 2026-12-21 („Od razu w Severity”).
- `o.Severity("APP0002", …)` bez takiej reguły → `ArgumentException` od razu przy wywołaniu, komunikat wymienia identyfikatory wbudowane i dodane — źródło: zasada „typo fails loudly” (`MigrationGuardOptions.cs:40-41`).
- Reguła zwraca diagnostykę o innym `RuleId` niż własne `Id` → silnik wycisza i nadpisuje po `RuleId` diagnostyki, jak dziś — źródło: `MigrationAnalyzer.cs:72-80`, bez zmiany.
- Reguła rzuca wyjątek → wychodzi z `Assert` i `Analyze` bez opakowania — źródło: `MigrationAnalyzer.cs:65-70, brak try wokół `rule.Analyze``.
- `[SafeToRun("APP0001", …)]` na migracji → znalezisko reguły użytkownika trafia do „acknowledged”, jak dla reguł wbudowanych — źródło: `MigrationAnalyzer.cs:72-76`; `CustomRuleTests.cs:97`.
- Reguła użytkownika na migracji z baseline → nie uruchamia się — źródło: `MigrationAnalyzer.cs:59-63`.
- `WriteBaseline` z dodanymi regułami → reguły nie mają wpływu — źródło: `MigrationCheck.cs:101-123` (bez analizy).

**MC0010**
- Migracja z `Sql("SET lock_timeout = '5s'")` i `Sql("CREATE INDEX CONCURRENTLY …", suppressTransaction: true)` → brak MC0010; MC0008 nadal widzi timeout — źródło: decyzja usera 2026-12-21; `LockTimeoutRule.cs:24`.
- Jedna `SqlOperation` z `SET lock_timeout = '5s'; UPDATE …` → liczona, bo nie każda instrukcja jest rozpoznana — źródło: decyzja usera 2026-12-21 („każda instrukcja to rada”).
- Trzy nierozpoznane `SqlOperation` w jednej migracji → jedno MC0010 z liczbą 3 — źródło: decyzja usera 2026-12-21.
- `SqlOperation` z samym komentarzem albo pustym tekstem → liczona, bo nie ma niepustego fragmentu do rozpoznania — źródło: wybór planu (konserwatywnie: brak dowodu rady to zgłoszenie).
- `Sql("SET lock_timeout = '5s';\n")` (końcowy `;` i znak nowej linii) → nieliczona; pusty fragment po `;` jest ignorowany — źródło: decyzja usera 2026-12-21; `Ops.cs:144-145` zwraca resztę po ostatnim `;` jako osobny fragment.
- `Sql("CREATE INDEX CONCURRENTLY ix ON t (c)")` bez `suppressTransaction: true` → liczona, MC0010 z liczbą 1 — źródło: rada `PostgreSqlProfile.cs:29-30` („CONCURRENTLY cannot run inside a transaction”).
- Migracja po zastosowaniu rady MC0006/MC0012/MC0015 (`ALTER TABLE … NOT VALID`, `VALIDATE CONSTRAINT`, `USING INDEX`) → nadal MC0010; strona reguły to opisuje — źródło: zamknięta lista rozpoznawanych form (SPEC §8).
- `CONCURRENTLY` w literale albo komentarzu (`SELECT 'CREATE INDEX CONCURRENTLY'`) → instrukcja zaczyna się od `SELECT`, więc liczona — źródło: istniejący podział poza literałami i komentarzami (`Ops.cs:68-82`, `:90`, `:151`).
- `SET LOCAL lock_timeout`, `SET SESSION lock_wait_timeout`, `set lock_timeout` → rozpoznane — źródło: decyzja usera 2026-12-21; formy z `MySqlProfile.cs:105` oraz bez rozróżniania wielkości liter jak `StartsStatement`.
- `CREATE INDEX CONCURRENTLY` w projekcie SQL Server albo MySQL → rozpoznane także tam, bo reguła jest niezależna od providera; taka instrukcja i tak nie wykona się na tych bazach — źródło: wybór planu (MC0010 jest provider-agnostic, `RawSqlRule.cs:8`).
- `[SafeToRun("MC0010", …)]` → wycisza jedno zbiorcze znalezisko migracji — źródło: `MigrationAnalyzer.cs:72-76`.
- `Down` z surowym SQL → bez MC0010, jak dziś — źródło: `RawSqlRule.cs:16` (tylko `Up`).

## Przykłady

- `dotnet migration-check --assembly <Fixtures.dll> --context FixturesContext --baseline-ref <commit z wszystkimi migracjami fixture'ów>` w repozytorium z tymi plikami → kod 0, `0` przeanalizowanych, notatka `19 migration(s) present on <ref> were skipped (--baseline-ref).` (decyzja usera 2026-12-21; 19 migracji fixture'ów wg `README.md:201`).
- To samo z refem, w którym brakuje plików `DropCustomerBio` → kod 1, jedyne analizowane migracje to te nieobecne w refie, w tym MC0001 dla `20260716160227_DropCustomerBio` (decyzja usera 2026-12-21; `README.md:203-206`).
- `--baseline-ref origin/main` w płytkim klonie bez `origin/main` → kod 2, stderr `migration-check error: git ref 'origin/main' could not be resolved …` z podpowiedzią o `fetch-depth: 0` (decyzja usera 2026-12-21).
- `--baseline-ref --open-files-in-pager=x` → kod 2 bez uruchamiania gita (wybór planu, bezpieczeństwo).
- `MigrationCheck.Assert<FixturesContext>` z PostgreSQL 16, wbudowanymi regułami błędów obniżonymi do Warning jak w `MigrationCheckEndToEndTests.cs:137-146` i `o.AddRule(reguła APP0001 zgłaszająca Error dla UPDATE w SqlOperation)` → `MigrationGuardException`, raport zawiera `APP0001 error` w migracji `20260717063332_AddOrderSummaryWithBackfill` (decyzja usera 2026-12-21; jedyny `Sql(...)` w fixture'ach: `AddOrderSummaryWithBackfill.cs:21-22`).
- To samo z dodatkowym `o.Severity("APP0001", Severity.Warning)` po `AddRule` → brak wyjątku; `Analyze` zwraca znalezisko `APP0001` na poziomie Warning (decyzja usera 2026-12-21; obietnica `README.md:434-435`).
- `o.AddRule(regułaOId("MC0019"))` → `ArgumentException` o zarezerwowanym prefiksie (decyzja usera 2026-12-21).
- Migracja z `Sql("SET lock_timeout = '5s'")` i `Sql("CREATE INDEX CONCURRENTLY ix ON t (c)", suppressTransaction: true)` na PostgreSQL → brak MC0010 (decyzja usera 2026-12-21).
- Migracja z trzema `Sql("UPDATE …")` → jedno `MC0010 info: Raw SQL that MigrationGuard cannot analyze (3 operation(s)) — review it manually; this migration was not fully checked.` (decyzja usera 2026-12-21).
- `Sql("SET lock_timeout = '5s';\n")` i `Sql("CREATE INDEX CONCURRENTLY ix ON t (c);\n", suppressTransaction: true)` → brak MC0010 (decyzja usera 2026-12-21).
- `--baseline-ref` wskazujący commit sprzed pierwszej migracji → wszystkie migracje analizowane, notatka `0 migration(s) present on <ref> (<krótki SHA>) were skipped (--baseline-ref).` (decyzja planu o notatce).
- `AddOrderSummaryWithBackfill` (jeden `Sql("UPDATE …")`) → nadal MC0007, MC0009, MC0010 (`MigrationCheckEndToEndTests.cs:47`, bez zmiany oczekiwań).
- Migracja z `Sql("CREATE INDEX ix ON t (c)")` → jedno MC0010 ze wskazówką o `CONCURRENTLY` (`RawSqlRule.cs:22-23`, zachowane).

## Poza zakresem

- Baseline z gita w trybie testowym (`MigrationCheck`) i klucz `baselineRef` w `migrationguard.json` — decyzja usera 2026-12-21 (kontrakt tylko w CLI).
- Analiza zmienionej treści starej migracji przy baseline z gita — decyzja usera 2026-12-21 (definicja „nowej”).
- Pobieranie refu przez narzędzie (`git fetch`) — narzędzie nie łączy się z siecią; historię dostarcza CI (`fetch-depth: 0`).
- Własne reguły w CLI (ładowanie assembly reguł z konfiguracji) — treść zadania dotyczy `MigrationCheck.Assert`; wymagałoby osobnej decyzji o ładowaniu kodu w izolowanym kontekście (ADR-002).
- Upublicznienie `Ops` i klas reguł dla autorów reguł — brak wymagania; internal→public można dodać później bez łamania (`NOTES.md:387-389`).
- Ukrywanie znalezisk Info w raporcie tekstowym i zmiany formatu SARIF poza liczbą wyników — nie należą do decyzji o MC0010.
- Dokładniejsza wskazówka MC0010 (sprawdzanie `CONCURRENTLY` w obrębie jednej instrukcji zamiast w całym tekście) — dziś `Contains` na całości (`Ops.cs:214-215`); poza wymaganiem tego wydania.
- Automatyczne przepisywanie migracji i runner z timeoutami — decyzja właściciela (poza zakresem projektu, `README.md:468-470`).
- Utworzenie tagu `v0.5.0`, wydania na GitHubie i publikacja na nuget.org — robi je user.

## Weryfikacja

- `dotnet build MigrationGuard.sln -c Release` bez ostrzeżeń; `dotnet test MigrationGuard.sln -c Release` zielone, z liczbą przebiegów z wyniku (punkt odniesienia: 374 po wydaniu 0.4.0, `docs/plans/release-0-4-0/PLAN.md` Run log).
- Testy baseline z gita wymagają `git` w PATH; runner `ubuntu-latest` w CI go ma.
- Uruchomienie w działaniu:
  - `dotnet pack` do katalogu tymczasowego, potem `dotnet tool install MigrationGuard.Tool --tool-path <tmp> --add-source <pakiety> --version 0.5.0`;
  - `migration-check --assembly tests/MigrationGuard.Fixtures/bin/Release/net8.0/MigrationGuard.Fixtures.dll --context FixturesContext --baseline-ref HEAD` z katalogu repo → kod 0 i notatka o pominiętych migracjach;
  - to samo z `--baseline-ref` wskazującym commit sprzed dodania części migracji fixture'ów → analizowane tylko te migracje;
  - to samo z `--baseline-ref nie-istnieje` → kod 2 z podpowiedzią.
- Po stronie usera przed tagiem: CI na `master` zielone; potem `git tag v0.5.0` i `git push origin v0.5.0`.

## Ryzyka

- CI użytkowników z płytkim klonem dostaje kod 2 → podpowiedź w komunikacie i przykład z `fetch-depth: 0` w README; kod 2 to celowo „nie wiem”, a nie fałszywa zieleń.
- Edycja starej migracji na gałęzi przechodzi bez analizy → opis ograniczenia w README i ADR-004; EF nie uruchamia ponownie migracji już zastosowanej, więc ryzyko dotyczy tylko nowych baz.
- Regex po tekście atrybutu nie rozpozna identyfikatora zapisanego przez stałą (`[Migration(Ids.X)]`) → taka migracja jest analizowana. Kierunek jest bezpieczny: nadmiar analizy, nie pominięcie. EF generuje literał w pliku `.Designer.cs`.
- Zakleszczenie przy dużym wyjściu gita, gdy stdout i stderr nie są czytane równolegle → czytanie równoległe i limit czasu w Zmianach; wzorzec w `RuntimeSelectionTests.cs:47-60`.
- Zachowanie `git grep -o` i `rev-parse --quiet` opisane z dokumentacji gita, niesprawdzone komendą w tej sesji → testy narzędzia na prawdziwym repozytorium przypinają kontrakt przed wydaniem.
- Testing 0.4 obok Core 0.5 (np. osobna aktualizacja Core przez Dependabota) skompiluje `o.AddRule`, ale stary `MigrationCheck` nie uruchomi reguł → README podaje wymaganie `MigrationGuard.Testing` ≥ 0.5.0.
- Użytkownik z MC0010 na poziomie Error przestaje dostawać błędy za rozpoznane instrukcje → notatka wydania w NOTES i na stronie reguły. W wersji 0.x to dopuszczalna zmiana zachowania (wniosek).
- `MigrationGuardConfiguration.Rules` i `AddRule` wchodzą do publicznego API zamrażanego w 1.0 → minimalny zakres: jeden członek w każdym typie, bez nowych typów (decyzje usera 2026-12-21).
- Rozpoznawanie rad rozszerza skan MC0010 poza `Contains` → poprawka SPEC w tym samym wydaniu, ten sam mechanizm co MC0007/MC0009, bez parsowania.
- Strona `KeelMatrix.EfGuard` nie opisuje sposobu wyznaczania nowych migracji → nie wiadomo, czy semantyka jest identyczna; „odpowiednik” dotyczy formy wywołania. Niesprawdzone: repozytorium konkurenta na GitHubie.

## Run log

- 2026-12-21: plan napisany przez /spec w podsesji orkiestratora. User zapytał „Co rekomendujesz biorąc pod uwagę najlepsze praktyki?”, po rekomendacji odpowiedział „Przyjmuję wszystkie (Recommended)” na cztery decyzje: identyfikatory z drzewa refu, flaga `--baseline-ref`, `o.AddRule` z rezerwacją `MC`, MC0010 jedno na migrację z rozpoznaniem rad narzędzia. Podziału wydania nie proponowano: dwie funkcje są małe, baseline z gita średni.
- 2026-12-21: recenzja `plan-reviewer` (GAPS, 20 uwag). Decyzje usera: Q-01 „Configuration.Rules (Recommended)”, Q-02 „Od razu w Severity (Recommended)”, Q-14 „Akceptować, kod 0 (Recommended)”. Rozstrzygnięte w planie ze źródłem: Q-03 (zamknięta lista form, pozostałe rady nadal dają MC0010), Q-05 (CONCURRENTLY tylko z `suppressTransaction`), Q-11 (całe drzewo refu), Q-12 (notatka zawsze, z refem i krótkim SHA), Q-13 (pusty `Id` → `ArgumentException`). Poprawione: Q-04, Q-06, Q-07, Q-08, Q-09, Q-10, Q-15, Q-16 (usunięte `--end-of-options`), Q-19, Q-20; Q-17 i Q-18 w Ryzykach i README.
- 2026-12-21: wizualizacja planu do akceptacji: https://claude.ai/artifact/HGePemboW85z7DTParkEb9
- 2026-12-21: user zaakceptował plan („Akceptuję plan (Recommended)”). Następny krok: `/clear`, potem `/implement release-0-5-0`.
- 2026-12-21 /implement: branch `feat/release-0-5-0` od `origin/master` (nowy branch wynika z treści zadania, bez pytania). Punkt odniesienia potwierdzony: 374 zielone przebiegi.
- 2026-12-21 /implement: zachowanie gita sprawdzone na repozytorium tymczasowym (git 2.56.1.windows.2). Zgodnie z planem: kod 1 dla nierozwiązywalnego refu, 128 poza repozytorium, `git grep` 0/1, `:(top)` z podkatalogu, jedno dopasowanie na linię. Różnice względem planu:
  - `-I` pomija pliki oznaczone `-diff` w `.gitattributes` (częste dla `*.Designer.cs`) → `-a` zamiast `-I`, zgodnie z definicją „w plikach `.cs` drzewa refu”;
  - `^HEAD` daje kod 0 i wynik `^<sha>` → wynik musi być jednym pełnym SHA, inaczej „could not be resolved”;
  - ustawienia `grep.lineNumber`/`grep.column` dodają przedrostki do linii → wyrażenie w C# nie jest zakotwiczone na początku linii;
  - start procesu po samej nazwie `git` uruchamia na Windows `git.exe` z bieżącego katalogu (analizowany checkout) → git szukany tylko w bezwzględnych wpisach `PATH`;
  - w klonie częściowym `git grep` sam dociąga pliki z serwera → decyzja usera: „Zablokować, kod 2 (Recommended, Z zadania)”, `GIT_NO_LAZY_FETCH=1`.
- 2026-12-21 /implement: decyzja usera o `SET lock_timeout` w MC0010: „Tylko samo ustawienie (Recommended)”. Różni się od litery planu (rozpoznanie po początku instrukcji): po wartości nic nie może już stać, bo T-SQL nie wymaga średnika, a `SET` w MySQL przyjmuje listę. Formy `CONCURRENTLY` zostają rozpoznawane po początku: są tylko dla PostgreSQL, który wymaga średnika między instrukcjami.
- 2026-12-21 /implement: pierwszy przykład planu pomija krótki SHA w notatce; wykonano wersję z sekcji Decyzje (z SHA). Nowe testy padały na asercjach przed implementacją. Wspólne uruchamianie narzędzia jako procesu wydzielone z `RuntimeSelectionTests` do `ToolProcess`.
- 2026-12-21 /implement: `code-review` high i `security-review` (bez podatności HIGH/MEDIUM). Naprawione z testami, które najpierw padały: `#` jako operator PostgreSQL ukrywał resztę linii przed MC0010; wykonywalny komentarz MySQL/MariaDB (`/*! … */`, `/*M! … */`) uciszał MC0010; katalog udający gołe repozytorium w podkatalogu checkoutu podmieniał ref (kod 0) → `safe.bareRepository=explicit`, kod 2.
- 2026-12-21 /implement: `simplify` — mniej procesów gita w testach, krótsza inicjalizacja notatek w `ToolRunner`, test pilnujący, że SQL z rady MC0008 każdego dostawcy nie daje MC0010. Wizualizacja uzupełniona o różnice względem planu.
- 2026-12-21 /implement: `verify` — build Release bez ostrzeżeń, 538 zielonych przebiegów (punkt odniesienia: 374), 0 pominiętych, format czysty. Paczka 0.5.0 zainstalowana lokalnie jako narzędzie, na `FixturesContext`: `--baseline-ref HEAD` → kod 0, 19 pominiętych; commit z 6 z 19 migracji (43d1f2a) → analizowane 13; `--baseline-ref nie-istnieje` → kod 2 z podpowiedzią.
