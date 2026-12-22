# Run log — c2 (manifest, runner i pierwsze przebiegi)

- 2026-12-22: branch `feat/evidence-c2` od `origin/master` `7b9f557`. Warunki etapu sprawdzone: c1, e1 i 0.6.0-e2 są w gałęzi domyślnej. Żaden obcy projekt nie został pobrany, zbudowany ani uruchomiony poza GitHub Actions.
- 2026-12-22: decyzje, których plan nie rozstrzyga:
  - **Runner uruchamia wydane narzędzie, a nie jego kopię.** Woła `ToolRunner` z dodatkową regułą, która niczego nie zgłasza, a tylko zapamiętuje odczytane migracje. Test porównuje znaleziska z wynikiem SARIF narzędzia uruchomionego osobno.
  - **Numer operacji przy znalezisku.** Diagnostyka podaje tylko linię, a jedna linia może dodać wiele operacji. Runner daje regułom numer operacji w miejscu linii i potem wraca do prawdziwej linii.
  - **Osobny proces na każdy kontekst.** Migracja może zakończyć proces, a zestawy załadowane przez jeden kontekst nie mogą pomóc następnemu.
  - **Provider jest podany w manifeście**, bo jeden zestaw może mieć dwa (BLAZAM), a wtedy narzędzie nie zgaduje. Wersja bazy to wartość domyślna narzędzia: PostgreSQL 16, SQL Server 2022, MySQL 8.
  - **Drugi przebieg z dużymi tabelami** jest już tutaj, bo korzysta z tych samych odczytanych migracji. Edycje SQL Server i cechy kształtu dodaje c3.
  - Build ma cztery własne właściwości: ostrzeżenia nie są błędami, bez audytu paczek i bez analizatorów, a paczki są kopiowane obok zestawu (tego wymaga narzędzie). Zmieniają to, co przerywa build, a nie izolację.
  - Wynik jest sprawdzany dwa razy tym samym kodem: na maszynie, która go zebrała, przed zapisem do artefaktu, i w zadaniu raportu. Zadanie raportu buduje runner od nowa, a nie bierze go z zadania, w którym działał obcy kod.
  - `corpus.yml` najpierw buduje i analizuje w izolacji nasze własne projekty testowe. Błąd skryptu wychodzi więc przed uruchomieniem obcego kodu.
  - Testy runnera są w `tools/MigrationGuard.Corpus.Tests/`, a projekt udający aplikację web w `tools/MigrationGuard.Corpus.WebFixture/`. Plan wymienia tylko `tools/MigrationGuard.Corpus/`. Do czasu dodania do rozwiązania w c3 uruchamia je tylko `corpus.yml`.
- 2026-12-22: przebiegi w GitHub Actions:
  - [51030077482](https://github.com/Mefju08/Migration-Guard/actions/runs/51030077482): jeden mały projekt (Sitecore), wszystko zielone; 26 migracji, w tym jedna z surowym SQL, tak jak przy badaniu źródeł.
  - [51031105048](https://github.com/Mefju08/Migration-Guard/actions/runs/51031105048): wszystkie 13. Dwa projekty odrzuciła kontrola wyniku, a jeden był zielony bez ani jednej migracji. Wszystkie trzy przyczyny leżały w runnerze i mają testy:
    - identyfikator migracji może mieć spacje (`dotnet ef migrations add "Hash API tokens"`), a kontrola ich nie dopuszczała;
    - brakujące zestawy ASP.NET Core były dokładane ręcznie, więc zostawała starsza wersja zestawu, który ma i narzędzie, i środowisko uruchomieniowe. Teraz runner uruchamia się z dodatkowym frameworkiem w `runtimeconfig.json` i o wersji decyduje host .NET;
    - projekt bez żadnej odczytanej migracji kończy się teraz czerwonym zadaniem.
  - [51033254814](https://github.com/Mefju08/Migration-Guard/actions/runs/51033254814): wszystkie 13 zielone, na kodzie `3763482`.
  - [51037478239](https://github.com/Mefju08/Migration-Guard/actions/runs/51037478239): wszystkie 13 zielone, na kodzie `85bc06e`, czyli po przeglądach. Każdy plik wyniku jest taki sam co do bajtu jak w poprzednim przebiegu.
- 2026-12-22: **wynik: 13 z 13 projektów zbudowanych i przeanalizowanych**; rezerwowe nie były potrzebne i nie były uruchamiane. Żaden projekt nie zażądał nazwy spoza listy, nie przekroczył czasu ani pamięci. Żaden limit nie został zmieniony, a lista dodatkowych nazw jest pusta. Najwięcej miejsca zajął explore-education-statistics (5344 MB z 8 GB), a najdłużej trwał bitwarden (80 i 86 s w dwóch przebiegach). Razem 1804 odczytane migracje, 14 nieodczytanych, 20 427 operacji i 2838 znalezisk przy ustawieniach domyślnych.

| Projekt | DbContext | Baza | EF Core | Migracje | Nieodczytane | Operacje | Migracje z SQL | Operacje SQL | Znaleziska | Przy dużych tabelach |
|---|---|---|---|---|---|---|---|---|---|---|
| bitwarden/server | DatabaseContext | postgresql | 8.0.11 | 180 | 6 | 596 | 6,1% | 2,0% | 237 | 404 |
| bitwarden/server | DatabaseContext | mysql | 8.0.11 | 180 | 7 | 591 | 6,1% | 2,0% | 135 | 303 |
| btcpayserver/btcpayserver | ApplicationDbContext ¹ | postgresql | 10.0.16 | 36 | 0 | 110 | 72,2% | 34,5% | 54 | 73 |
| Valour-Software/Valour | ValourDb | postgresql | 10.0.15 | 107 | 0 | 440 | 26,2% | 14,8% | 92 | 179 |
| OpenShock/API | MigrationOpenShockContext ¹ | postgresql | 11.0.1 | 53 | 1 | 553 | 43,4% | 11,6% | 278 | 322 |
| bcgov/healthgateway | GatewayDbContext | postgresql | 10.0.15 | 144 | 0 | 542 | 18,1% | 8,7% | 262 | 399 |
| digdir/dialogporten | DialogDbContext ¹ | postgresql | 10.0.16 | 72 | 0 | 400 | 26,4% | 12,8% | 178 | 242 |
| eclipse-tractusx/portal-backend | PortalDbContext | postgresql | 10.0.9 | 38 | 0 | 1 107 | 78,9% | 31,7% | 232 | 270 |
| dfe-analytical-services/explore-education-statistics | ContentDbContext ¹ | sqlserver | 10.0.16 | 202 | 0 | 863 | 46,5% | 18,9% | 461 | 661 |
| dfe-analytical-services/explore-education-statistics | UsersAndRolesDbContext ¹ | sqlserver | 10.0.16 | 19 | 0 | 63 | 10,5% | 3,2% | 21 | 39 |
| dfe-analytical-services/explore-education-statistics | StatisticsDbContext | sqlserver | 10.0.16 | 75 | 0 | 11 858 | 70,7% | 98,5% | 137 | 168 |
| dfe-analytical-services/explore-education-statistics | PublicDataDbContext ¹ | postgresql | 10.0.16 | 11 | 0 | 105 | 36,4% | 3,8% | 20 | 31 |
| Informatievlaanderen/organisation-registry | OrganisationRegistryContext | sqlserver | 10.0.8 | 328 | 0 | 1 112 | 14,6% | 14,5% | 371 | 736 |
| Blazam-App/BLAZAM | SqlDatabaseContext | sqlserver | 10.0.14 | 45 | 0 | 338 | 2,2% | 0,3% | 64 | 137 |
| Blazam-App/BLAZAM | MySqlDatabaseContext | mysql | 10.0.14 | 44 | 0 | 373 | 2,3% | 0,3% | 55 | 99 |
| Sitecore/Mvp.Selections.Api | Context | sqlserver | 10.0.11 | 26 | 0 | 136 | 3,8% | 0,7% | 27 | 61 |
| ErsatzTV/legacy | TvContext | mysql | 10.0.16 | 172 | 0 | 872 | 26,7% | 13,8% | 194 | 329 |
| PiranhaCMS/piranha.core | SQLServerDb | sqlserver | 9.0.0 | 24 | 0 | 124 | 0,0% | 0,0% | 7 | 42 |
| PiranhaCMS/piranha.core | PostgreSqlDb | postgresql | 9.0.1 | 24 | 0 | 122 | 0,0% | 0,0% | 7 | 31 |
| PiranhaCMS/piranha.core | MySqlDb | mysql | 9.0.0 | 24 | 0 | 122 | 0,0% | 0,0% | 6 | 30 |

  ¹ Wydane narzędzie tego nie czyta, bo zestaw potrzebuje ASP.NET Core.

  „Nieprzeanalizowany SQL” (MC0010) to te same operacje co „Operacje SQL”, z wyjątkiem Valour (10,0% zamiast 14,8%), gdzie część SQL to polecenia z rad narzędzia. Udziały zawyża jedna migracja: `InitialCreate_Custom` w explore-education-statistics ma 10 958 operacji. Bez kontekstu `StatisticsDbContext` surowy SQL to 12,8% operacji.
- 2026-12-22: co widać w znaleziskach. Obejrzano próbki, a nie wszystkie; to nie są werdykty i żadna reguła nie została zmieniona. Potwierdzone w kodzie projektu i narzędzia:
  - **Narzędzie nie czyta zestawów, które potrzebują ASP.NET Core.** Jego `runtimeconfig.json` ma tylko `Microsoft.NETCore.App`, więc jeden typ z ASP.NET Core w zestawie kończy analizę kodem 2, a rada w komunikacie (dołożyć paczki obok zestawu) nie pomaga. Dotyczy 6 z 20 kontekstów w 4 z 13 projektów: btcpayserver, OpenShock, dialogporten i trzy konteksty explore-education-statistics. Odtwarza to `MigrationGuard.Corpus.WebFixture`. Runner dokłada framework i zaznacza to w wyniku, więc bez poprawki narzędzia raport opisywałby coś, czego użytkownik nie uruchomi.
  - **`Down`, który rzuca inny wyjątek niż `NotSupportedException` i `NotImplementedException`, odbiera całą analizę migracji.** Wszystkie 14 nieodczytanych migracji ma w `Down` zwykłe `Exception` albo `InvalidOperationException` z informacją, że migracji nie da się cofnąć, np. [bitwarden](https://github.com/bitwarden/server/blob/b256b8d46f7e28dc675b5e0ff8b650496cef5300/util/PostgresMigrations/Migrations/20250513151148_AddUseOrganizationDomains.cs#L24) i [OpenShock](https://github.com/OpenShock/API/blob/22d508ac930cf9d61c0387db06d04c384ac7b465/Common/Migrations/20241123181710_Hash%20API%20tokens.cs). `Up` jest czytelny, a narzędzie i tak kończy się kodem 2 (`MigrationLoader.ReadDownOperations`).
  - **MC0005 zgłasza zmianę typu, której nie ma.** Gdy migracja nie podaje nowego typu, a podaje stary (tak generował starszy EF Core), reguła porównuje brak z nazwą i zgłasza Error. Strona reguły mówi, że gdy brakuje jednego z typów kolumny, do zgłoszenia wystarcza zmiana typu CLR. W tych przykładach typ CLR się nie zmienia, więc wniosek: reguła nie powinna nic zgłosić. Przykłady: [zmiana samej wartości domyślnej](https://github.com/PiranhaCMS/piranha.core/blob/90f9636b10f9e80b2bfaf7c45daa61d01d012f5a/data/Piranha.Data.EF.PostgreSql/Migrations/20200517214107_AddPageInformation.cs#L12), [zmiana samego NOT NULL](https://github.com/bcgov/healthgateway/blob/6e9743507f8ff1a74a1f7c4a19cb6b48cc8f11d7/Apps/Database/src/Migrations/20200601194243_UpdateMessagingVerification.cs#L32), [wydłużenie `varchar`](https://github.com/bcgov/healthgateway/blob/6e9743507f8ff1a74a1f7c4a19cb6b48cc8f11d7/Apps/Database/src/Migrations/20200422234729_SupportEncryption.cs#L40). Takich zgłoszeń jest 10 z 53 na poziomie Error dla PostgreSQL i 1 z 59 dla MySQL.
  - **MC0009 nie sprawdza, czy `Down` usuwa to, co uzupełnił `Up`.** [Tutaj](https://github.com/Informatievlaanderen/organisation-registry/blob/5a8244018a54b59e4690bdb77ec5297e13361156/src/OrganisationRegistry.SqlServer/Migrations/20200921104750_CreateKboTerminationListItemView.cs#L14) `UPDATE` zmienia tabelę `KboSyncQueue`, a `Down` usuwa tylko nową tabelę `OrganisationTerminationList`. Ile jest takich znalezisk, nie policzono.
  - **MC0002 przy zmianie samego schematu** mówi „Renames table "X" to "X"” i nie wymienia schematu, np. [tutaj](https://github.com/Informatievlaanderen/organisation-registry/blob/5a8244018a54b59e4690bdb77ec5297e13361156/src/OrganisationRegistry.SqlServer/Migrations/20210915091743_MoveToBackofficeSchema.cs#L12). Samo zgłoszenie jest słuszne; myli tekst.
  - Klasa migracji bez atrybutu `[Migration]` jest czytana i liczona, np. [`AddUseOrganizationDomainsData`](https://github.com/bitwarden/server/blob/b256b8d46f7e28dc675b5e0ff8b650496cef5300/util/PostgresMigrations/Migrations/20250513151149_AddUseOrganizationDomainsData.cs). Wniosek, nie sprawdzony uruchomieniem: EF Core jej nie wykona, bo szuka migracji po tym atrybucie.
- 2026-12-22: `code-review` (high): 7 uwag. Naprawione, z testami dla zmian w runnerze: migracja, która kończy proces kodem 0, odbierała wyniki całego projektu; awaria reguł zostawiała zielone zadanie; projekt bez wyniku znikał z podsumowania; liczba błędów w wyniku nie miała limitu, a za duże podsumowanie GitHub odrzuca w całości; nietypowe nazwy wyjątków; opis kodów błędów. Zostaje do c3, zgodnie z planem: testy runnera nie działają na PR, dopóki nie ma go w rozwiązaniu.
- 2026-12-22: `security-review`: bez podatności i bez osłabienia izolacji z c1. Naprawione: wyniki wszystkich projektów trafiały do jednego wspólnego katalogu, więc zadanie, z którego kod by uciekł, mogło podmienić wynik innego projektu; teraz każdy artefakt ma własny katalog. Przyjęte ograniczenia:
  - Test izolacji używa obrazu SDK 10.0, a trzy projekty budują się na obrazie 11.0. Izolację dają opcje kontenera, wspólne dla obu obrazów; `corpus/hostile/` nie należy do plików tego etapu.
  - Identyfikatory migracji, ścieżki i teksty błędów mają sprawdzone znaki, ale treść wybiera projekt. Raport z c3 ma je wypisywać jako kod, a w adresach kodować.
- 2026-12-22: `simplify`: o tym, czy projekt jest zanalizowany, decyduje polecenie runnera `analyzed` z testami, a nie `jq` w workflow; limit rozmiaru wyniku sprawdza runner przy odczycie, a nie `find`; podsumowanie powstaje w jednej pętli; procesy w testach mają limit czasu. Pominięte: czytanie manifestu i logów w runnerze zamiast w `project.sh` (więcej poleceń bez usunięcia reguł), wspólna akcja z przygotowaniem .NET (inne workflow w repo też powtarzają te kroki) i analiza własnych projektów równolegle z obcymi, bo celowo idzie przed nimi.
- 2026-12-22: dla c3:
  - Do rozwiązania trzeba dodać `MigrationGuard.Corpus`, `MigrationGuard.Corpus.Tests` i `MigrationGuard.Corpus.WebFixture`.
  - Znalezisko wskazuje operację numerem w liście operacji migracji. Linia nie wystarcza: jedna może dodać tysiące operacji. MC0007 i MC0009 zgłaszają raz na migrację.
  - To samo znalezisko jest w obu przebiegach (domyślnym i z dużymi tabelami), więc nie wolno ich sumować.
  - Identyfikatory i ścieżki mogą mieć spacje, więc w odnośnikach trzeba je zakodować.
  - bitwarden, BLAZAM i Piranha mają te same zmiany dla kilku baz, a w OpenShock 60 z 71 zmian nazw jest w pięciu migracjach. „Niezależne znaleziska” z planu trzeba liczyć z uwzględnieniem tego.
  - Jedyny projekt z EF Core 9 to Piranha, a jedyny z EF Core 8 to bitwarden.
- 2026-12-22: `verify`: build Release bez ostrzeżeń, 69 testów runnera i 1062 testy rozwiązania zaliczone, żaden nie pominięty, format czysty. PR: https://github.com/Mefju08/Migration-Guard/pull/16. CI na `85bc06e` zielone, razem z `Corpus isolation`.
