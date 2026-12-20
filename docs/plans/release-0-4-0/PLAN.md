# Wydanie utrzymaniowe 0.4.0: działający restore, .NET 11 / EF Core 11, nowa nazwa repo

Zadanie: wydanie utrzymaniowe 0.4.0 MigrationGuard — (1) naprawa restore (NU1902/NU1903), (2) wsparcie .NET 11 / EF Core 11 z decyzją o polityce frameworków, (3) porządek po zmianie nazwy repo `Migration-Analyzer` → `Migration-Guard` i nieaktualne zdanie w README.md:20 · Zadanie finansowe: nie

Plan nie zmienia żadnej reguły (MC0001–MC0018), formatu raportu, kodów wyjścia ani publicznego API pakietów.

## Stan obecny

Sprawdzone 2026-12-20 na SDK 11.0.101 (zainstalowane runtime'y: 8.0.34, 9.0.23, 10.0.16, 11.0.1).

- `dotnet test MigrationGuard.sln` zatrzymuje się na przywracaniu pakietów: 3 z 11 projektów się nie przywracają (`MigrationGuard.Tool`, `MigrationGuard.Tool.Tests`, `MigrationGuard.FixturesEf10`), żaden test nie rusza — wynik komendy.
- Przyczyna 1: `Microsoft.Build.Tasks.Git` 8.0.0 (zależność przechodnia `Microsoft.SourceLink.GitHub` 8.0.0) ma lukę GHSA-23fw-v26w-5fgq, a `TreatWarningsAsErrors` zamienia NU1902 w błąd — `Directory.Build.props:8`, `Directory.Build.props:39`. Dla wersji 8.0.0 nie istnieje poprawiona wersja NuGet (treść advisory).
- Przyczyna 2: `System.Security.Cryptography.Xml` 10.0.10 i przechodni `System.Security.Cryptography.Pkcs` 10.0.10 mają luki naprawione w 10.0.13 — `tests/MigrationGuard.FixturesEf10/MigrationGuard.FixturesEf10.csproj:22`.
- Padają tylko projekty z celem net10.0, bo NuGet audytuje zależności przechodnie, gdy którykolwiek framework projektu to net10.0 lub wyższy (dokumentacja NuGet „Auditing packages”). Każdy projekt, który dostanie net11.0, podlega temu samemu.
- SourceLink dla GitHuba jest wbudowany w SDK od .NET 8 i włączony domyślnie; referencja do pakietu nadpisuje wersję z SDK (README `dotnet/sourcelink`).
- Kod jest zdrowy: z `-p:NuGetAudit=false` przechodzi 340 przebiegów testów (213 Core, 77 Testing, 25 Tool net8.0, 25 Tool net10.0), build bez ostrzeżeń.
- Core i Testing celują w net8.0, Core wymaga `Microsoft.EntityFrameworkCore.Relational` 8.0.10 — `src/MigrationGuard.Core/MigrationGuard.Core.csproj:4`, `:10`. W grafie Core jedynym podatnym pakietem jest `Microsoft.Build.Tasks.Git` (wynik `dotnet list package --vulnerable --include-transitive`).
- Narzędzie celuje w `net8.0;net10.0` z `RollForward=Major` — `src/MigrationGuard.Tool/MigrationGuard.Tool.csproj:8`, `:13`. ADR-002 uzasadnia to tym, że proces net8 nie załaduje assembly net10 — `docs/adr/ADR-002-assembly-loading.md:217-222`.
- Eksperyment poza repo (projekt net11.0, Npgsql EF 11.0.0, dwie migracje z `dotnet-ef` 11.0.1):
  - build narzędzia net8.0 i net10.0 przy domyślnym wyborze runtime (na maszynie jest .NET 10) → kod wyjścia 2, `Could not load file or assembly 'System.Runtime, Version=11.0.0.0'`;
  - te same buildy uruchomione na runtime 11.0.1 (`DOTNET_ROLL_FORWARD=LatestMajor`) → kod wyjścia 1 i `0 not analyzed` dla celów EF 8 (`MigrationGuard.Fixtures`), EF 10 (`MigrationGuard.FixturesEf10`) i EF 11;
  - `MigrationCheck.Analyze` i `Assert` w procesie net11.0 z EF Core 11.0.1 (Core skompilowany pod EF 8.0.10) → analiza działa, diagnostyki zgłoszone;
  - migracje EF 11 (klasa `_20261220171403_Ef11InitialCreate`, file-scoped namespace) budują się z `TreatWarningsAsErrors` i `EnforceCodeStyleInBuild` bez ostrzeżeń.
- Identyfikator migracji pochodzi z atrybutu `[Migration]`, nazwa klasy jest tylko zapasem — `src/MigrationGuard.Core/MigrationLoader.cs:73`. Nowe nazwy klas w EF 11 nie zmieniają identyfikatorów w raporcie.
- Podpowiedź przy zbyt starym runtime każe „reinstall MigrationGuard.Tool” — `src/MigrationGuard.Tool/ToolRunner.cs:215-217`.
- Żaden test w repo nie sprawdza pakietu Testing ani narzędzia na EF 11; `MigrationGuard.Testing.Tests` celuje tylko w net8.0 — `tests/MigrationGuard.Testing.Tests/MigrationGuard.Testing.Tests.csproj:4`. Testy narzędzia wołają `ToolRunner.Run` w procesie testowym, więc nie sprawdzają, na jakim runtime uruchamia się zainstalowane narzędzie — `tests/MigrationGuard.Tool.Tests/Ef10TargetTests.cs:29-43`.
- Repo na GitHubie nazywa się `Mefju08/Migration-Guard` (`gh repo view`, `git remote -v`). Stara nazwa `Migration-Analyzer` występuje 35 razy w 6 plikach: `Directory.Build.props:27-28`, `src/MigrationGuard.Core/Rules/RuleDocs.cs:12`, `tests/MigrationGuard.Core.Tests/RuleDocsTests.cs:40`, `README.md` (28 wystąpień), komentarz `.github/workflows/release.yml:14`, historyczne wpisy `docs/NOTES.md:202` i `:254`. Stary adres odpowiada 301 na nowy (sprawdzony jeden URL).
- `README.md:19-20` twierdzi, że `strong_migrations` „had no counterpart in the .NET ecosystem”; na nuget.org są `KeelMatrix.EfGuard` i `EfMigrationSafety.Cli`.
- `README.md:487` podaje „Requires the .NET 8 SDK”; workflowy instalują tylko SDK 8.0.x i 10.0.x — `.github/workflows/ci.yml:24-26`, `.github/workflows/release.yml:35-37`.
- Globalne `dotnet-ef` na maszynie to 10.0.2; repo nie ma manifestu narzędzi ani `global.json`.

## Decyzje

- Core i Testing zostają na net8.0 z dolną granicą EF Core 8.0.10; narzędzie zachowuje build net8.0 — źródło: decyzja usera 2026-12-20 („Bez zmiany”). Powód: działa od EF 8 do EF 11 (sprawdzone), wersja w pakiecie to dolna granica, a podniesienie odcięłoby projekty na .NET 8 i 9.
- Narzędzie dostaje build net11.0 i `RollForward=LatestMajor`, z poprawką ADR-002 — źródło: decyzja usera 2026-12-20 („net11.0 + LatestMajor”). Powód: usuwa błąd z .NET 11 i zależność od corocznego wydania.
- Z README znika samo twierdzenie o braku odpowiednika w .NET; bez sekcji porównawczej — źródło: decyzja usera 2026-12-20 („Usunąć twierdzenie”).
- Referencja `Microsoft.SourceLink.GitHub` zostaje usunięta, a nie podbita — źródło: wybór planu — advisory nie daje poprawionej wersji 8.x, a SDK od .NET 8 ma SourceLink wbudowany (kanoniczny mechanizm platformy).
- W fixture EF 10 pakiety EF idą do najnowszych 10.0.x, a przypięcie `System.Security.Cryptography.Xml` znika — źródło: wybór planu — sprawdzone: z Npgsql EF 10.0.4 i EF Design 10.0.16 audyt nie zgłasza nic i pakietów `Cryptography.*` nie ma w grafie; dokumentacja NuGet zaleca aktualizację pakietu najbliższego referencji i usunięcie tymczasowego przypięcia.
- Podpowiedź przy zbyt starym runtime brzmi: `the target assembly requires a newer .NET runtime than the tool is running on ('<assembly>'). Install a .NET runtime that matches the target's framework; the tool runs on the newest installed runtime.` — bez zalecenia reinstalacji — źródło: konsekwencja decyzji usera 2026-12-20 o `LatestMajor` (po instalacji runtime'u narzędzie samo z niego skorzysta).
- Wszystkie odnośniki w kodzie, pakietach i README wskazują `https://github.com/Mefju08/Migration-Guard` — źródło: treść zadania.
- Wersja w `Directory.Build.props` to 0.4.0, a przykładowe wyjścia w README pokazują `/blob/v0.4.0/` — źródło: treść zadania („wydanie 0.4.0”) i konwencja commita `3389fbc`.
- Wsparcie EF 11 jest przypięte testami w obu trybach: narzędzie (fixture EF 11) i pakiet Testing w procesie — źródło: wybór planu — tryb Testing jest ścieżką podstawową (`docs/SPEC.md:19-22`), a dla EF 10 nie miał testu w repo, tylko walidację polową.
- Test pakietu Testing na EF 11 żyje w osobnym projekcie testowym net11.0 — źródło: wybór planu — `MigrationGuard.Fixtures` niesie providery EF 8 (Npgsql 8.0.10, SQL Server 8.0.10, Pomelo 8.0.3), których nie da się połączyć z EF 11 w jednym grafie pakietów.
- Polityka frameworków (net8.0 po końcu wsparcia dla Core, Testing i narzędzia; dolna granica EF Core 8.0.10; net8.0 porzucamy dopiero decyzją usera, np. gdy SDK zacznie zgłaszać NETSDK1138) jest zapisana trwale w ADR-002, a README podaje wspierane wersje — źródło: treść zadania („decyzja o polityce TFM”) i ADR-002:243 („document the compatibility contract”).
- `docs/SPEC.md` poza linią 15 nie jest aktualizowany, także o frameworki (`SPEC.md:55`, przykład w `SPEC.md:86`) — źródło: wybór planu — SPEC to dokument fazowy sprzed 0.1.0, nieaktualizowany przy 0.2.0 i 0.3.0; stan bieżący opisują ADR i NOTES.
- Fixture EF 11 odwzorowuje fixture EF 10: tabela z indeksem w pierwszej migracji i usunięcie kolumny w drugiej, generowane `dotnet-ef` 11.x zainstalowanym do katalogu tymczasowego (`--tool-path`) — źródło: wybór planu — konwencja „real `dotnet ef` migrations” (`docs/NOTES.md:31`), bez zmiany narzędzi globalnych i bez nowego manifestu w repo.
- README, ADR, strony reguł, komentarze i komunikaty zostają po angielsku; wpis w `docs/NOTES.md` po polsku — źródło: wybór planu — `docs/SPEC.md:70` i istniejące pliki; nowsze wpisy NOTES (od linii 298) są po polsku.
- Historyczne wpisy `docs/NOTES.md:202` i `:254` ze starą nazwą zostają bez zmian — źródło: wybór planu — NOTES to dziennik chronologiczny; zmianę nazwy opisuje nowy wpis.
- Przykłady w README i w opisie opcji `--assembly` pokazują net10.0 zamiast net8.0, a przykład CI instaluje `10.0.x` — źródło: decyzja usera 2026-12-20 („Przenieść na net10.0”).
- Zdanie w `docs/SPEC.md:15` o braku odpowiednika w .NET też traci to twierdzenie; reszta SPEC zostaje bez zmian — źródło: decyzja usera 2026-12-20 („Poprawić zdanie”).

## Opcje architektoniczne

Driver: narzędzie ma analizować assembly zbudowane pod dowolny główny runtime zainstalowany na maszynie, a przy niezgodności kończyć się kodem 2 (ADR-002, fail-safe).

| Wariant | Opis | Koszt i ryzyko |
|---|---|---|
| Bez zmiany | `net8.0;net10.0`, `RollForward=Major` | Zerowy koszt. Cele net11.0 nie działają, gdy na maszynie jest .NET 10 (odtworzone). |
| A. Build na każdy główny runtime | dodać net11.0, `RollForward=Major` (ADR-002) | Mały. Ten sam błąd wraca co rok do czasu wydania z nowym buildem. |
| B. Build net11.0 + `LatestMajor` (wybrany) | narzędzie działa na najnowszym zainstalowanym runtime | Mały: jedna właściwość i wpis w ADR. Narzędzie może trafić na runtime, na którym nie było testowane; chroni je fail-safe (kod 2). Odwracalne jedną linią w następnym wydaniu. |
| C. Uruchamianie pod konfiguracją runtime celu | proces potomny z `runtimeconfig` i `deps` analizowanego projektu | Duży: przebudowa ładowania i ADR-002. Poza zakresem tego wydania. |

Wybrano B decyzją usera 2026-12-20. Zmiana trafia do ADR-002 jako datowana sekcja i poprawka sekcji „Decision”; to nie są drzwi jednokierunkowe.

## Zmiany

- Restore i build przechodzą z włączonym audytem: znika referencja `Microsoft.SourceLink.GitHub` i jej komentarz; `PublishRepositoryUrl` zostaje — `Directory.Build.props`.
- Fixture EF 10 używa `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 i `Microsoft.EntityFrameworkCore.Design` 10.0.16, bez przypięcia `System.Security.Cryptography.Xml` — `tests/MigrationGuard.FixturesEf10/MigrationGuard.FixturesEf10.csproj`.
- Narzędzie buduje się dla `net8.0;net10.0;net11.0` i uruchamia na najnowszym zainstalowanym runtime (`RollForward=LatestMajor`); komentarz przy frameworkach opisuje nowy stan — `src/MigrationGuard.Tool/MigrationGuard.Tool.csproj`.
- Podpowiedź przy zbyt starym runtime zaleca instalację pasującego runtime'u .NET, bez reinstalacji narzędzia — `src/MigrationGuard.Tool/ToolRunner.cs`.
- Nowy fixture EF 11 (net11.0, zależności kopiowane obok dll jak w fixture EF 10) z dwiema wygenerowanymi migracjami; pakiety: `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0, `Microsoft.EntityFrameworkCore.Design` 11.0.1 i jawny `Microsoft.EntityFrameworkCore.Relational` 11.0.1, który ujednolica EF Core do jednej wersji (w eksperymencie ta sama referencja usunęła CS1705) — `tests/MigrationGuard.FixturesEf11/`, `MigrationGuard.sln`.
- Testy narzędzia działają też na net11.0 i przypinają obie połowy: host net11 analizuje cel EF 11, hosty net8 i net10 kończą się bezpiecznie kodem 2 z podpowiedzią. Podłączenie według wzorca fixture EF 10 (`MigrationGuard.Tool.Tests.csproj:31-34`, `Ef10TargetTests.cs:45-73`): referencja do fixture EF 11 bez ładowania assembly tylko dla net11.0, rozgałęzienie kompilacji po `NET11_0_OR_GREATER`, a referencja do fixture EF 10 obejmuje też net11.0, bo host net11 wchodzi w gałąź `NET10_0_OR_GREATER` — `tests/MigrationGuard.Tool.Tests/`.
- Nowy projekt testowy net11.0 przypina pakiet Testing w procesie z EF 11 — `tests/MigrationGuard.Testing.Ef11.Tests/`, `MigrationGuard.sln`.
- CI i wydanie instalują SDK 8.0.x, 10.0.x i 11.0.x — `.github/workflows/ci.yml`, `.github/workflows/release.yml`.
- Adres repo to `Mefju08/Migration-Guard` w metadanych pakietów, odnośnikach diagnostyk i SARIF, teście przypinającym nazwę oraz komentarzu polityki Trusted Publishing — `Directory.Build.props`, `src/MigrationGuard.Core/Rules/RuleDocs.cs`, `tests/MigrationGuard.Core.Tests/RuleDocsTests.cs`, `.github/workflows/release.yml`.
- Wersja 0.4.0 — `Directory.Build.props`.
- README: nowy adres repo we wszystkich odnośnikach; odnośniki `/blob/v0.3.0/` (linie 54, 59, 207) stają się `/blob/v0.4.0/`, a odnośniki `/blob/master/` zmieniają tylko nazwę repo; krótka informacja o zgodności (runtime'y .NET 8–11, EF Core 8–11, testowane w repo na EF 8, 10 i 11); zdanie z linii 19–20 bez twierdzenia o braku odpowiednika, wymagania builda (SDK 11 oraz runtime'y 8, 10 i 11 do testów), przykłady na net10.0, sekcja CLI opisuje działanie na najnowszym zainstalowanym runtime — `README.md`.
- Przykład w opisie opcji `--assembly` pokazuje net10.0 — `src/MigrationGuard.Tool/Program.cs`.
- README: ścieżki przykładów (linie 151, 186, 272) wskazują `net10.0`, przykład CI (linia 262) instaluje `dotnet-version: 10.0.x` — `README.md`.
- `docs/SPEC.md:15`: zdanie bez twierdzenia „which does not exist in the .NET ecosystem” — `docs/SPEC.md`.
- ADR-002: datowana sekcja „ALC vs EF Core 11 i wybór runtime” z wynikami eksperymentu i polityką frameworków; fragment `:215-222` (multi-target `net8.0;net10.0` jako jedyny mechanizm) oznaczony jako zastąpiony; do sekcji „Decision” nowy punkt: buildy net8.0, net10.0, net11.0 plus `LatestMajor` — `docs/adr/ADR-002-assembly-loading.md`.
- Wpis o wydaniu 0.4.0 (przyczyny błędów restore, usunięcie SourceLink, EF 11, `LatestMajor`, zmiana nazwy repo) — `docs/NOTES.md`.

## Edge cases

- Na maszynie jest tylko runtime .NET 8, cel net8.0 → narzędzie działa jak dotąd (build net8.0) — źródło: decyzja usera 2026-12-20 (zachowany net8.0).
- Na maszynie są runtime'y 10 i 11, cel net8.0 z EF 8 → narzędzie działa na runtime 11 i analizuje cel, `0 not analyzed` — źródło: eksperyment 2026-12-20.
- Cel wymaga runtime'u nowszego niż jakikolwiek zainstalowany → kod wyjścia 2 i podpowiedź o instalacji runtime'u, nigdy „clean” — źródło: ADR-002 (fail-safe), eksperyment (kod 2).
- Zainstalowany jest runtime w wersji preview → wydane narzędzie na niego nie przechodzi — źródło: dokumentacja .NET („Roll forward doesn't occur … between preview versions and release versions”); plan nie dodaje tu żadnej obsługi.
- Użytkownik ustawia `DOTNET_ROLL_FORWARD` → jego wartość ma pierwszeństwo przed ustawieniem narzędzia — źródło: dokumentacja .NET (kolejność: runtimeconfig, zmienna, parametr); bez obsługi w kodzie.
- Migracja EF 11 ma klasę o nazwie `_<id>_<Nazwa>` → raport pokazuje identyfikator z atrybutu `[Migration]`, bez podkreślenia — źródło: `MigrationLoader.cs:73`, eksperyment.
- Pakiety EF w fixture EF 11 muszą rozwiązać się do jednej wersji EF Core → inaczej projekt testowy w procesie nie skompiluje się (CS1705, zaobserwowane przy Npgsql EF 11.0.0 obok EF Design 11.0.1) — źródło: eksperyment 2026-12-20.
- Każdy projekt z celem net10.0 lub wyższym audytuje zależności przechodnie → nowa luka w grafie zatrzyma restore; naprawia się ją aktualizacją pakietu, nie wyciszeniem — źródło: dokumentacja NuGet, reguła projektu `TreatWarningsAsErrors`.
- Lokalny build 0.4.0 przed wypchnięciem tagu → odnośniki `/blob/v0.4.0/` dają 404 do czasu utworzenia tagu — źródło: istniejące zachowanie `RuleDocs.cs:19-21`; bez zmiany.

## Przykłady

- `dotnet restore MigrationGuard.sln` → 11 + 2 nowe projekty przywrócone, brak NU1902 i NU1903 (cel zadania).
- `RuleDocs.RepositoryUrl` → `https://github.com/Mefju08/Migration-Guard` (treść zadania).
- `RuleDocs.Link("MC0001")` w buildzie 0.4.0 → `https://github.com/Mefju08/Migration-Guard/blob/v0.4.0/docs/rules/MC0001.md` (`RuleDocs.cs:21`, treść zadania).
- Narzędzie na runtime 11, cel: fixture EF 11, kontekst fixture'a, provider PostgreSQL → kod wyjścia 1, `0 not analyzed`, MC0001 dla migracji usuwającej kolumnę; indeks na nowej tabeli nie jest zgłaszany (odwzorowanie `Ef10TargetTests.cs:51-58`, mechanizm potwierdzony eksperymentem).
- Proces hosta net8.0 albo net10.0, ten sam cel → kod wyjścia 2, na stderr `migration-check error` i `newer .NET runtime` (eksperyment: kod 2 dla obu buildów; `Ef10TargetTests.cs:69-71`).
- `DescribeMissingDependency` dla brakującego `System.Runtime, Version=11.0.0.0` → tekst zawiera `newer .NET runtime` i `Install a .NET runtime`, nie zawiera `reinstall` (decyzja o treści podpowiedzi).
- `MigrationCheck.Assert<kontekst EF 11>(o => o.Provider = DbProvider.PostgreSql(17))` w procesie net11.0 → `MigrationGuardException` z raportem zawierającym MC0001 (eksperyment potwierdził mechanizm na MC0018).
- Build `tools/net10.0` oraz `tools/net8.0` z pakietu 0.4.0, uruchomiony przez `dotnet <dll>` bez `DOTNET_ROLL_FORWARD` na maszynie z runtime'ami 10 i 11, cel: fixture EF 11 → działa na runtime 11, kod wyjścia 1, `0 not analyzed` (decyzja usera 2026-12-20; w 0.3.0 ten sam przypadek dawał kod 2).

## Poza zakresem

- Własne reguły w `MigrationCheck.Assert`, ciszej działające MC0010, baseline liczony względem gałęzi gita, porównanie z konkurencją w README — osobne kierunki z analizy, nie utrzymanie.
- Podbicie EF Core w Core i Testing, `System.CommandLine`, xunit, `Microsoft.NET.Test.Sdk`, `coverlet` — audyt nie zgłasza w nich podatności; decyzja usera zostawia dolną granicę EF 8.0.10.
- Uruchamianie analizy pod konfiguracją runtime celu (wariant C) — przebudowa architektury ładowania.
- Zmiana polityki Trusted Publishing na nuget.org, utworzenie tagu `v0.4.0` i wydań GitHub — robi je user (konto zewnętrzne, tagi poza uprawnieniami sesji).
- Niezamknięte luki reguł z NOTES (MariaDB, MC0012/MC0015 na MySQL, MC0005 na SQL Server, MC0016) — brak związku z wydaniem utrzymaniowym.
- Przepisywanie historycznych wpisów NOTES ze starą nazwą repo — dziennik chronologiczny.

## Weryfikacja

- `dotnet restore MigrationGuard.sln` bez błędów; `dotnet list MigrationGuard.sln package --vulnerable --include-transitive` nie wymienia żadnego pakietu.
- `dotnet build MigrationGuard.sln -c Release` bez ostrzeżeń; `dotnet test MigrationGuard.sln -c Release` zielone, liczba przebiegów nie mniejsza niż 340 plus nowe testy EF 11 (podać liczbę z wyniku).
- `dotnet pack MigrationGuard.sln -c Release -o <katalog tymczasowy>`: 4 pakiety; `.nuspec` każdego ma `repository` z adresem `Migration-Guard` i commitem (dowód, że wbudowany SourceLink działa bez pakietu); pakiet narzędzia zawiera `tools/net8.0`, `tools/net10.0`, `tools/net11.0`, a każdy `runtimeconfig.json` ma `"rollForward": "LatestMajor"`.
- Uruchomienie w działaniu: `dotnet tool install MigrationGuard.Tool --tool-path <katalog tymczasowy> --add-source <katalog z pakietami> --version 0.4.0`, potem `migration-check` na zbudowanym fixture EF 11 → kod wyjścia 1, `0 not analyzed`, odnośniki `docs:` z `Migration-Guard/blob/v0.4.0/`; to samo na `MigrationGuard.Fixtures` (EF 8) i `MigrationGuard.FixturesEf10` → kod wyjścia 1, `0 not analyzed`.
- Dowód `LatestMajor`: z rozpakowanego pakietu narzędzia uruchomić `dotnet <...>/tools/net10.0/any/MigrationGuard.Tool.dll` i to samo dla `tools/net8.0`, bez `DOTNET_ROLL_FORWARD`, na fixture EF 11 → kod wyjścia 1 i `0 not analyzed` (instalacja przez SDK 11 wybiera zapewne build net11.0, więc sama nie dowodzi roll-forward).
- Po stronie usera przed tagiem: polityka Trusted Publishing na nuget.org wskazuje repozytorium `Migration-Guard`; CI na `master` zielone; dopiero potem `git tag v0.4.0` i `git push origin v0.4.0`.

## Ryzyka

- Polityka Trusted Publishing na nuget.org może nadal wskazywać starą nazwę repo i odrzucić publikację → user sprawdza politykę przed tagiem (krok w Weryfikacji); niesprawdzone z tej sesji.
- Publikacja po wypchnięciu tagu może odpaść z 401 na polityce → user poprawia politykę na nuget.org i ponawia workflow Release dla tagu `v0.4.0` („Re-run jobs”), bez nowego tagu; `--skip-duplicate` w `release.yml` czyni ponowienie bezpiecznym.
- Pakiety 0.1.0–0.3.0 mają w diagnostykach stary adres i działają dzięki przekierowaniu 301 → pod kontem `Mefju08` nie zakładać repo o nazwie `Migration-Analyzer`.
- `LatestMajor` uruchomi narzędzie na przyszłym runtime, na którym nie było testowane → fail-safe ADR-002 (kod 2 zamiast „clean”) plus testy na net8.0, net10.0 i net11.0; odwracalne jedną linią.
- Przyszły SDK może zacząć zgłaszać NETSDK1138 dla net8.0, a `TreatWarningsAsErrors` zamieni to w błąd (dziś build net8.0 na SDK 11.0.101 nie daje ostrzeżeń) → wtedy decyzja usera: porzucić net8.0 albo jawnie ustawić `CheckEolTargetFramework`.
- CI na GitHubie nie było uruchamiane od 2026-07-20 → pierwszy przebieg po zmianach jest częścią weryfikacji; `setup-dotnet` musi dostarczyć SDK 11.0.x.
- Fixture EF 10 po podbiciu pakietów zachowuje migracje wygenerowane przez EF 10.0.0 (`ProductVersion` w plikach designer) → bez regeneracji; test narzędzia na EF 10 pokaże, czy cel nadal się analizuje.
- Globalne `dotnet-ef` to 10.0.2 → fixture EF 11 generować narzędziem 11.x z katalogu tymczasowego; nie aktualizować narzędzia globalnego bez zgody usera.

## Run log

- 2026-12-20: plan napisany przez /spec. Decyzje usera z tego dnia: zachować net8.0 i EF Core ≥ 8.0.10; dodać net11.0 i `RollForward=LatestMajor`; usunąć z README twierdzenie o braku odpowiednika w .NET.
- 2026-12-20: recenzja `plan-reviewer` (GAPS, 11 uwag): naniesione Q-01–Q-04 i Q-07–Q-10; Q-05 i Q-06 rozstrzygnięte przez usera (przykłady na net10.0; poprawić zdanie w SPEC.md:15); Q-11 (osobny projekt testów Testing na EF 11) zostaje do potwierdzenia przy akceptacji planu.
- 2026-12-20: user zaakceptował plan („Akceptuję plan”), razem z nowym projektem `MigrationGuard.Testing.Ef11.Tests` (Q-11). Wizualizacja pominięta: zmiana bez przepływu przez komponenty.
- 2026-12-20 /implement: branch `fix/release-0-4-0` (wybór usera). Restore naprawiony (SourceLink usunięty, fixture EF 10 → Npgsql 10.0.4 / Design 10.0.16), 340 testów zielonych. Rozbieżność z Weryfikacją: `--vulnerable` wymieniał pakiety przechodnie testowych projektów net8.0 (Fixtures, Testing.Tests); decyzja usera: Fixtures → SqlServer/Design 8.0.34, Npgsql EF 8.0.11, jawny MySqlConnector 2.6.1 (Pomelo 8.0.3 to ostatnie 8.x; GHSA-473q-m89c-ghf8). Lista pusta, 340 zielonych.
- 2026-12-20 /implement: czerwone testy (RuleDocs nazwa repo, podpowiedź runtime, `RuntimeSelectionTests` pod `Major` → kod 2) → kod; fixture EF 11 (migracje `20261220211242_Ef11InitialCreate`, `20261220211251_Ef11DropWidgetLegacy`, `dotnet-ef` 11.0.1 z katalogu tymczasowego), `Ef11TargetTests`, `MigrationGuard.Testing.Ef11.Tests`; dodatkowy test `RuntimeSelectionTests` (nie było go w planie) przypina przykład `LatestMajor` automatycznie. README miało 29 wystąpień starej nazwy (plan: 28; linia 488 ma dwa). `dotnet sln add` w SDK 11 dodaje referencje projektu i odmawia przy duplikacie — użyto `--include-references false`. Build bez ostrzeżeń, 374 przebiegi zielone.
- 2026-12-20 /implement: code-review high bez ważnych findingów; drobne poprawki w zmienianych testach (timeout procesu, host `dotnet` z instalacji bieżącego runtime'u, sprzątanie plików konfiguracji), simplify (warunek `IsTargetFrameworkCompatible`, wspólne helpery EF 11). verify: build Release bez ostrzeżeń, 374 testy (0 padniętych, 0 pominiętych), format delty PASS. Weryfikacja z planu: 4 pakiety z `repository` Migration-Guard + commit, `rollForward: LatestMajor` we wszystkich buildach narzędzia, zainstalowane narzędzie na EF 8/10/11 → kod 1, `0 not analyzed`, odnośniki `/blob/v0.4.0/`; `dotnet tools/net8.0|net10.0` bez `DOTNET_ROLL_FORWARD` na EF 11 → kod 1.
