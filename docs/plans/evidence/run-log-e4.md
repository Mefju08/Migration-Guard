# Run log — e4 (providery MySQL)

- 2026-12-22: branch `feat/evidence-e4` od `feat/evidence-e3`, po zielonym CI PR 14. PR idzie do `master` i czeka na scalenie PR 11, 13 i 14.
- 2026-12-22, pomiar przed kodem: nazwa, którą provider podaje w EF Core, jest w każdym sprawdzonym wydaniu równa nazwie jego zestawu, więc wystarcza referencja zestawu z migracjami:

| Paczka | Wydania | `ActiveProvider` i nazwa zestawu |
|---|---|---|
| Pomelo | 8.0.3, 9.0.0 | `Pomelo.EntityFrameworkCore.MySql` |
| Microting | 9.0.0, 9.0.8, 10.0.3, 10.0.5 | `Pomelo.EntityFrameworkCore.MySql` |
| Microting | 10.0.6, 10.0.16, 11.0.1 | `Microting.EntityFrameworkCore.MySql` |
| Oracle | 8.0.31, 9.0.20, 10.0.12 | `MySql.EntityFrameworkCore` |

- 2026-12-22, **różnica między pomiarem a planem**: plan zakładał, że MC0014 milczy dla Oracle tylko przez inną nazwę adnotacji. SQL generatora Oracle jest jednak inny w dwóch miejscach, które zmieniają wynik. Wydania 8.0.31, 9.0.20 i 10.0.12 dają dla przypadków laboratorium ten sam SQL, a na MySQL 8.4 i 9.7 zmierzono wydanie 8.0.31:
  - **`stored: true` jest pomijane.** Polecenie nie ma słowa `STORED`, więc powstaje kolumna wirtualna (`ALGORITHM=INSTANT`). MC0013 milczy dla tego providera, bo zgłoszenie byłoby fałszywym alarmem;
  - **`AUTO_INCREMENT` jest pomijane, gdy kolumna ma wartość domyślną**, a `migrations add` zapisuje ją zawsze (`defaultValue: 0`, sprawdzone na prawdziwej migracji w `MigrationGuard.FixturesOracle`). Powstaje zwykła kolumna, też `INSTANT`. MC0014 milczy w tym przypadku, a strona reguły mówi, że kolumna sama nie liczy;
  - bez wartości domyślnej MySQL odrzuca polecenie (błąd 1075), bo provider nie dopisuje klucza. Reguła nadal zgłasza Error;
  - 17 z 21 przypadków z innym SQL ma ten sam wynik co Pomelo.
- 2026-12-22: najpierw sygnatury z dotychczasowym zachowaniem i testy (10 padło na asercjach), potem kod.
- 2026-12-22: decyzje, których plan nie rozstrzygał:
  - wykrywanie i nadanie nazwy skonfigurowanemu `mysql` są w jednej metodzie `ProviderDetector.Resolve`, z której korzystają CLI i `MigrationCheck`. Wcześniej oba miejsca miały własny warunek;
  - nazwę paczki dostaje `MySqlProfile` przez drugi, opcjonalny parametr konstruktora. `DbProvider.MySql(wersja)` się nie zmienia;
  - `IdentityValueGenerationAnnotation` zastępuje `IsIdentityColumn(AddColumnOperation)`: profil ocenia całą operację, bo dla Oracle liczy się także wartość domyślna;
  - Oracle jest drugim providerem w tym samym programie laboratorium (`net8.0`), bo obie paczki mieszczą się w jednej budowie. Polecenie `measure mysql …` mierzy po Pomelo te przypadki, dla których Oracle ma inny SQL, i zapisuje `mysql-<wersja>-oracle.json`. Workflow nie wymaga zmiany;
  - w macierzy inny EF Core albo provider ma własny wiersz tylko tam, gdzie wynik jest inny. Pozostałe wyniki są w plikach danych, a test pilnuje, że każdy przypadek z innym SQL ma pomiar;
  - fixture'y to trzy projekty z jednym modelem (`tests/MigrationGuard.FixturesMySql/`) i własnymi migracjami z `dotnet ef`. W każdym jedna operacja działa tylko dla nazwy własnego providera, więc MC0001 pokazuje, jaką nazwę dostała migracja;
  - paczka Oracle jest na licencji GPL-2.0 z wyjątkiem dla FOSS. Jest tylko w projektach testowych, które nie są pakowane.
- 2026-12-22, sprawdzenie spoza testów: ta sama migracja w dziesięciu innych budowach, razem dziewięć wydań (Pomelo 9.0.0; Microting 9.0.0, 9.0.8, 10.0.3, 10.0.5, 10.0.6, 10.0.16; Oracle 9.0.20 na .NET 8 i 9, 10.0.12) i przeanalizowana przez CLI. W każdej budowie warunek na nazwę, którą podał sam provider, był spełniony.
- 2026-12-22, przegląd (`code-review`, poziom high): 4 drobne uwagi, 3 poprawione, jedna opisana:
  - macierz zestawiała „EF Core 8” z „Oracle's provider”, choć oba wiersze są z EF Core 8. Teraz na MySQL podaje wersję EF Core i provider;
  - komentarze `MySqlProfile` i `ProviderDetector` mówią, że nazwa paczki z referencji wygrywa z nazwą podaną w konstruktorze i że wykrywanie działa też dla skonfigurowanego MySQL;
  - zostawione: zestaw migracji, który nie używa żadnego typu Oracle, nie ma referencji do jego paczki, więc przy skonfigurowanym `mysql` dostaje nazwę Pomelo (tak chce plan) i MC0013 może dać fałszywy alarm. Strona MC0013 to opisuje; w teście można podać `new MySqlProfile(8, "MySql.EntityFrameworkCore")`, w CLI nie ma na to opcji.
- 2026-12-22, `security-review`: pominięty. Zmiana czyta nazwy referencji z zestawu, który narzędzie i tak ładuje; nie dotyka uwierzytelniania, sekretów, uprawnień ani poleceń budowanych z danych użytkownika.
- Zgodność wstecz (przed 1.0):
  - `BREAKING`, wynik narzędzia: projekty z Microting (od 10.0.6) albo z providerem Oracle, które nie podają providera, są teraz wykrywane jako MySQL i dostają reguły MySQL. Dotychczas działały tylko reguły niezależne od bazy. Istniejące migracje można objąć baseline'em;
  - `BREAKING`, publiczne API: `ProviderProfile.IdentityValueGenerationAnnotation` usunięte, w zamian `IsIdentityColumn(AddColumnOperation)`. Dotyczy autorów własnych profili i reguł;
  - `RISKY`, wynik narzędzia: przy `"provider": "mysql"` migracje z Microting i Oracle widzą nazwę własnej paczki w `ActiveProvider`, więc warunek w migracji może wybrać inną gałąź niż dotąd. To jest gałąź z wdrożenia. MC0013 nie zgłasza się już dla providera Oracle;
  - `RISKY`, publiczne API: `ProviderDetector.Detection.Note` może być `null`; konstruktor `MySqlProfile` ma dodatkowy parametr opcjonalny, więc skompilowane rozszerzenia trzeba zbudować ponownie;
  - `SAFE`: nowa metoda `ProviderDetector.Resolve`; notatka o wykryciu MySQL ma dodatkowe zdanie o MariaDB;
  - `SAFE`: opcje CLI, klucze konfiguracji, kody wyjścia, SARIF, baseline i `[SafeToRun]` bez zmian.
- 2026-12-22, porządki (`simplify`): prostsze zebranie nazw referencji w `ProviderDetector`, prostsze porównanie z wierszem odniesienia w macierzy, jeden plik kontekstu dla Pomelo i Microting. Odrzucone:
  - wybór MySQL bez konfiguracji, gdy są dwie paczki MySQL: narzędzie nie zgaduje providera, a przy skonfigurowanym `mysql` mówi o tym notatką;
  - wspólne publiczne stałe z nazwami paczek: powiększyłyby publiczne API tylko dla testów;
  - jeden kontener na oba providery w laboratorium: oszczędza sekundy przy ręcznym albo cotygodniowym pomiarze.
- 2026-12-22, `verify`: build Release 0 ostrzeżeń; 1062 testy zielone w 8 przebiegach, 0 pominiętych, bez Dockera; cztery paczki. `measure mysql 8.4` i `9.7` w obu budowach zgodne z repo. PostgreSQL nie był mierzony ponownie, bo jego przypadki się nie zmieniły, a test zgodności porównuje ich SQL; powtarza to workflow w PR. `dotnet format` na Windows zgłasza tylko pięć linii sprzed e4 w `Ops.cs` i `ToolRunner.cs` (chce CRLF wbrew `.gitattributes`).
- 2026-12-22, oddane: [PR 15](https://github.com/Mefju08/Migration-Guard/pull/15).
