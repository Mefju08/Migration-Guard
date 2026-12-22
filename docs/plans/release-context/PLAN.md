# Kontekst wydania i zespołu: ocena na tle działającej wersji, wynik w pull requeście, wyjątki i droga do 1.0

Zadanie: etap 3 rozwoju MigrationGuard, w pięciu punktach: (1) zgodność z poprzednim wydaniem: operacje oceniane na tle modelu, którego używa wydana wersja aplikacji, tak żeby MC0001 i MC0002 odróżniały „wydanie jeszcze tego używa” od „nikt już tego nie używa” na końcu wzorca expand/contract; (2) integracja z CI: akcja GitHub, adnotacje w Azure DevOps, format GitLab Code Quality; (3) katalog tabel w repo z klasami rozmiaru zamiast listy `largeTables`, z zapytaniem, którym zespół sam go wypełni; (4) wyjątek na jedną operację, z linkiem do zgody i datą wygaśnięcia; (5) stabilny wynik JSON i krótka instrukcja dla agentów AI, które piszą migracje. Do tego warunki zamrożenia API jako 1.0 · Zadanie finansowe: nie

Skrót źródła „pełnomocnictwo” znaczy: pełnomocnictwo właściciela z 2026-12-21 do samodzielnego rozstrzygania decyzji na korzyść jakości; przed 1.0 zgodność wstecz nie jest ograniczeniem. „Próba” znaczy: uruchomione 2026-12-22 na własnych projektach poza repozytorium.

Plan obejmuje wydania 0.9.0 „kontekst wydania i raporty CI” (etapy r1–r7), 0.10.0 „pull request i zespół” (p1–p5) i 1.0 (v1–v2). Narzędzie nadal nie łączy się z bazą użytkownika, nie wykonuje migracji, nie parsuje SQL i nie ma serwera ani telemetrii.

## Stan obecny

Kod: `master` `695219a`. Etap e5b planu `docs/plans/evidence/PLAN.md` jest w otwartym PR, etapy e6–e7 i c3–c5 przed startem.

**Co wiedzą dziś reguły**
- MC0001 i MC0002 zgłaszają Error dla każdej operacji usunięcia i zmiany nazwy i nie czytają modelu — `src/MigrationGuard.Core/Rules/DropColumnOrTableRule.cs`, `Rules/RenameRule.cs`. Poprawny koniec expand/contract dostaje więc ten sam błąd co usunięcie za wcześnie.
- `MigrationInfo` nie ma modelu migracji — `src/MigrationGuard.Core/MigrationInfo.cs`. Żadne miejsce w `src/` nie używa `TargetModel`.
- `--baseline-ref` czyta z gita tylko identyfikatory migracji i pomija migracje znane gałęzi bazowej — `src/MigrationGuard.Tool/GitBaseline.cs`, ADR-004. Gałąź bazowa to nie to samo co wydanie: zmiana scalona, ale niewdrożona, już na niej jest.
- CLI ładuje migracje razem z własnym EF Core 8.0.10 — `src/MigrationGuard.Tool/MigrationsLoadContext.cs`, `src/MigrationGuard.Core/MigrationGuard.Core.csproj`. Paczka testowa działa na EF Core użytkownika.

**Próba: co mówi model.** EF Core 8.0.11, 9.0.4, 10.0.4 i 11.0.0 z Npgsql, migracje z `dotnet ef`, baza PostgreSQL 18. Wyniki są takie same na wszystkich czterech wersjach, chyba że napisano inaczej.

| Przypadek | Wynik próby | Co z tego wynika |
|---|---|---|
| Usunięcie właściwości i `migrations add` | EF od razu generuje `DropColumn` | Model poprzedniej migracji **zawsze** ma usuwaną kolumnę. Porównanie z poprzednią migracją zamiast z wydaniem niczego nie rozstrzyga |
| Expand/contract: migracja, z której usunięto wygenerowany `DropColumn`, wydanie, potem ręczny `DropColumn` | Model wydania nie ma kolumny; następne `migrations add` daje pustą migrację | To jedyny kształt, w którym model wydania potwierdza koniec wzorca |
| Usunięcie za wcześnie | Model wydania ma kolumnę. Stary kod na nowym schemacie: błąd 42703 przy odczycie i zapisie | MC0001 ma rację |
| Zmiana nazwy właściwości | EF generuje `RenameColumn`; model wydania ma starą nazwę | MC0002 ma rację |
| Usunięcie encji | EF generuje `DropTable`; model wydania ma tabelę | MC0001 ma rację |
| Kolumna zdjęta z modelu, nadal w bazie, `NOT NULL` bez wartości domyślnej | Odczyt działa, stary kod zapisuje, **`INSERT` nowej wersji pada: 23502** | Obecna rada MC0001 („stop using the column and deploy first”) prowadzi do awarii |
| Ta sama kolumna z dopuszczonym `NULL` | Nowa wersja zapisuje, ale **stara nie odczyta jej wiersza**: `InvalidCastException`, „Column 'Bio' is null” | Dopuszczenie `NULL` psuje wersję, która jeszcze działa |
| Ta sama kolumna z wartością domyślną w bazie | Zapis i odczyt działają w obu wersjach | To jest poprawny pierwszy krok dla wymaganej kolumny |
| `AddColumn` wymaganej kolumny | EF pisze `NOT NULL DEFAULT ''`, więc baza ma wartość domyślną, której nie ma w modelu (EF 8–10; na 11 nie sprawdzono) | O wartości domyślnej decyduje historia operacji, a nie sam model |
| Kod bez kolumny, wydany bez migracji | EF 9–11: `Migrate()` rzuca `PendingModelChangesWarning`; EF 8 przechodzi | Model wydania mówi wtedy „używa”, choć kod już nie używa. To fałszywy alarm, nie fałszywe „bezpiecznie” |
| **Dwie gałęzie dodały migracje równolegle, git je scalił** | EF 8–10: bez konfliktu. Model ostatniej migracji **nie ma** kolumny z drugiej gałęzi, a snapshot ją ma. EF 11: konflikt na `LastMigrationId` | Sam `TargetModel` ostatniej migracji dałby **fałszywe „bezpiecznie”** |
| Treść `BuildModel` w snapshocie i `BuildTargetModel` w pliku `Designer` ostatniej migracji | Identyczna na 8–11; różna po scaleniu gałęzi. Po dodaniu pustej migracji znów identyczna (EF 8–10) | Porównanie tekstu wykrywa ten przypadek bez parsowania C# |

Dokumentacja opisuje rozjechane drzewa migracji tak samo: ostatnia migracja nie zawiera zmian z drugiej gałęzi, a do EF Core 10 git może je scalić bez konfliktu ([zespoły i migracje](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/teams)). Wyjątek z EF Core 9 opisuje [lista zmian łamiących](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-9.0/breaking-changes).

**Próba: czy da się odczytać model**
- Narzędzie z EF Core 8.0.10 czyta proste modele z EF 8–11, ale model z typem posiadanym w JSON z EF 10 i 11 kończy się `MissingMethodException` (`HasColumnType`).
- Ten sam czytnik, skompilowany z EF Core 8 i załadowany do osobnego kontekstu razem z EF Core użytkownika, odczytał wszystkie modele: 28 własnych (w tym TPH, TPT, typ posiadany, JSON, typ złożony, podział na dwie tabele, tabela łącząca, schematy, widok, właściwość-cień) i 56 z fixture'ów tego repo (Npgsql, SQL Server, Pomelo, Microting, Oracle; EF 8, 10 i 11).
- Kolumny z modelu zgadzały się z kolumnami odtworzonymi z operacji w 80 z 84 modeli. Pozostałe cztery to celowo zostawiona kolumna, po jednej na wersję EF.
- Nazwę kolumny JSON trzeba czytać z adnotacji: metoda `GetContainerColumnName` ma w EF 10 inną sygnaturę.
- Średni czas odczytu to 1–4 ms na model; pierwszy kontekst w procesie potrzebuje do 0,3 s.

**Próba: czego model nie wie.** `git grep` po źródłach wydania, całymi słowami i bez rozróżniania wielkości liter, z pominięciem plików migracji tego kontekstu, znalazł użycie `bio` w surowym SQL klasy i `"Bio"` w pliku z widokiem, a nie zgłosił `Biology`. Takich użyć model nie pokazuje.

**Raporty i wyjątki**
- `--format` zna `text` i `sarif`, jeden na uruchomienie — `src/MigrationGuard.Tool/ToolRunner.cs`. Kto chce mieć log, adnotacje i plik, uruchamia narzędzie kilka razy.
- `[SafeToRun]` wycisza regułę dla całej migracji, bez końca — `src/MigrationGuard.Annotations/SafeToRunAttribute.cs`, `Engine/MigrationAnalyzer.cs`.
- Po każdym błędzie raport podaje gotowy atrybut do wklejenia: `[SafeToRun("MC0001", "why it is safe here")]` — `src/MigrationGuard.Tool/ConsoleReport.cs`, `src/MigrationGuard.Core/DiagnosticFormatter.cs`. Agent, który wykonuje polecenia z komunikatu, dostaje więc instrukcję obejścia (wniosek).
- Znalezisko nie mówi maszynie, której operacji dotyczy; nazwa jest tylko w treści — `src/MigrationGuard.Core/Diagnostic.cs`.
- `largeTables` to lista nazw bez schematu. Używają jej MC0008 i MC0011 — `AnalysisContext.cs`, `Configuration/ConfigFileDto.cs`. Korpus uruchamia przez nią drugi przebieg — `tools/MigrationGuard.Corpus/ContextAnalysis.cs`.

**Platformy CI — z dokumentacji, odczytane 2026-12-22**

| Platforma | Fakt |
|---|---|
| GitHub, adnotacje | `::error file=,line=,title=::` oraz `warning` i `notice` ([polecenia](https://docs.github.com/en/actions/reference/workflows-and-actions/workflow-commands)). Limit 10 ostrzeżeń i 10 błędów na krok ([Checks API](https://docs.github.com/en/rest/checks/runs)); 10 `notice` na krok i 50 na zadanie podaje tylko [actions/toolkit](https://github.com/actions/toolkit/blob/main/docs/problem-matchers.md) |
| GitHub, podsumowanie | 1 MiB na krok; większe nie zostanie wgrane (ta sama strona poleceń) |
| GitHub, SARIF | 10 MB po gzip, 25 000 wyników na przebieg, pokazywane 5000 ([SARIF](https://docs.github.com/en/code-security/code-scanning/integrating-with-code-scanning/sarif-support-for-code-scanning)) |
| GitHub, akcja | Działa z dowolnego katalogu publicznego repo (`owner/repo/ścieżka@ref`) ([składnia](https://docs.github.com/en/actions/reference/workflows-and-actions/metadata-syntax)). Marketplace wymaga publicznego repo z jednym `action.yml` w korzeniu, unikalnej nazwy, 2FA i przyjęcia warunków, i mówi, że repo ma zawierać tylko pliki potrzebne akcji ([publikacja](https://docs.github.com/en/actions/how-tos/create-and-publish-actions/publish-in-github-marketplace)) |
| Azure DevOps | `##vso[task.logissue type=error;sourcepath=;linenumber=;code=;]`, typ tylko `error` albo `warning`; `;` `\r` `\n` `]` koduje się jako `%3B` `%0D` `%0A` `%5D`, a `%` jako `%AZP25`; `task.uploadsummary` przyjmuje Markdown ([polecenia](https://learn.microsoft.com/en-us/azure/devops/pipelines/scripts/logging-commands)). Strona mówi o osi czasu zadania i nie wspomina o pull requeście |
| Skąd agent czyta polecenia | Azure DevOps szuka `##vso[` w **dowolnym miejscu** linii ([kod](https://github.com/microsoft/azure-pipelines-agent/blob/master/src/Microsoft.VisualStudio.Services.Agent/Command.cs)). GitHub obcina odstępy na początku linii i szuka `::`, a starszego `##[` szuka w dowolnym miejscu ([kod](https://github.com/actions/runner/blob/main/src/Runner.Common/ActionCommand.cs)) |
| GitLab | Jedna tablica JSON; pola `description`, `check_name`, `fingerprint`, `location.path`, `location.lines.begin`, `severity` (`info`, `minor`, `major`, `critical`, `blocker`); bez BOM, ścieżka bez `./`; powtórzony `fingerprint` znika. Raport w merge requeście jest w każdym planie, widok przy zmienionej linii tylko w Ultimate ([Code Quality](https://docs.gitlab.com/ci/testing/code_quality/)) |

**Katalog tabel.** Zapytania zwracające klasy rozmiaru jako JSON zadziałały na PostgreSQL 15 i 18 (także tabela partycjonowana) i na MySQL 9.7. SQL Server nie był sprawdzony. Podobny katalog prowadzi u siebie GitLab: klasa rozmiaru w pliku opisu każdej tabeli ([słownik](https://gitlab.com/gitlab-org/gitlab/-/raw/master/doc/development/database/database_dictionary.md)).

**Publiczne API.** 33 typy: 30 w `Core`, 2 w `Testing`, 1 w `Annotations` (odczytane refleksją). Same profile providerów mają po kilkadziesiąt członków z tekstami rad.

## Decyzje

**1. Skąd bierze się model wydania**
- Wydanie wskazuje użytkownik: `--release-ref <ref>` w CLI. To commit albo tag wersji, która **działa** na bazie, a nie gałąź docelowa — źródło: zadanie („model, którego używa wydana wersja”); próba. Opis opcji mówi wprost, że `origin/main` jest poprawne tylko wtedy, gdy każde scalenie wdraża się przed następnym.
- Porównanie źródeł:

| Źródło | Co naprawdę mówi | Decyzja |
|---|---|---|
| `TargetModel` ostatniej wydanej migracji z bieżącego zestawu | Model w chwili jej utworzenia. Kłamie po scaleniu równoległych gałęzi | Używany, ale tylko po potwierdzeniu ze snapshotem |
| Snapshot z refa gita | Prawdziwy model po scaleniach, ale to tekst C# | Używany jako tekst do porównania, bez parsowania |
| Zestaw zbudowany z poprzedniego wydania | To samo co snapshot, bez gita | Odrzucony: każdy pipeline budowałby projekt dwa razy, a wiedzy nie przybywa (ADR-004, wariant C) |
| Model uruchomionego `DbContext` wydania | Jedyny widzi kod wydany bez migracji | Odrzucony: wymaga utworzenia kontekstu z konfiguracją aplikacji. Gdy kod przestał używać kolumny bez migracji, skutkiem jest fałszywy alarm. Gdy zaczął jej znów używać bez migracji, model milczy i zostaje przeszukanie źródeł (decyzja 2) |

  Źródło: zadanie; próba; pełnomocnictwo.
- Ostatnia wydana migracja to najpóźniejsza migracja tego kontekstu, której identyfikator jest na refie. Identyfikatory czyta istniejący mechanizm z ADR-004 — źródło: ADR-004.
- Ten mechanizm nie widzi identyfikatora, który nie jest literałem, ani pliku w UTF-16. Dla baseline błąd jest bezpieczny, dla wydania nie: wydana migracja uchodziłaby za nową. Dlatego gdy na refie istnieje plik nazwany identyfikatorem migracji uznanej za niewydaną, kontekst jest niepewny — źródło: ADR-004, „Consequences”; zadanie („fałszywe «bezpiecznie»”).
- **Warunek pewności.** Treść `BuildModel` ze snapshotu na refie musi być taka sama jak treść `BuildTargetModel` w pliku `Designer` ostatniej wydanej migracji w bieżącym katalogu roboczym: wszystkie linie po nagłówku metody, bez końców linii i białych znaków na brzegach. Jedno porównanie wykrywa scalone gałęzie, ręcznie zmieniony plik i sklejenie migracji — źródło: próba; pełnomocnictwo.
- Gdy warunek nie jest spełniony albo modelu nie da się odczytać, kontekst wydania jest **niepewny**: MC0001 i MC0002 zgłaszają Error jak dziś, a nota podaje przyczynę. Dla scalonych gałęzi nota radzi dodać pustą migrację, która wyrównuje model — źródło: zadanie („fałszywe «bezpiecznie» jest gorsze niż fałszywy alarm”); próba.
- W CLI model czyta kopia `MigrationGuard.Core` załadowana do osobnego kontekstu razem z EF Core z katalogu użytkownika; na zewnątrz wychodzą tylko proste dane (tabela, kolumna, właściwość, wymagalność). Operacje migracji czyta się jak dotąd — źródło: próba.
- Migracje obecne na refie wydania są już wdrożone, więc pomija się je tak jak przy `--baseline-ref`. Obie opcje można podać razem; pomija się sumę zbiorów — źródło: ADR-004; pełnomocnictwo.
- „Pominięta” znaczy: nieoceniana, a nie: nieczytana. Migracje, których nie ma w wydaniu, a które pomija baseline, narzędzie czyta jako historię: do cofania nazw, do rozpoznania obiektów dodanych po wydaniu i do MC0019. Gdy takiej migracji nie da się odczytać, kontekst jest niepewny; kodu 2 to nie daje — źródło: `ToolRunner.cs` i `MigrationCheck.cs` (dziś taka migracja wchodzi do silnika pusta); zadanie.
- Za wdrażane razem uważa się wszystkie migracje spoza wydania, także te pominięte przez baseline. Bez `--release-ref` zostaje zasada z ADR-004. Tak samo działa `o.ReleaseRef` — źródło: ADR-004, „One deployment”; EF Core 9 wykonuje je w jednej transakcji.
- Ref, którego nie da się rozwiązać, pusta wartość, brak gita i połączenie z `--write-baseline` to kod 2; w paczce testowej wyjątek — źródło: ADR-004.

**2. Werdykty MC0001 i MC0002**
- Pytanie brzmi: czy wydanie mapuje tabelę albo kolumnę pod nazwą, którą ma ona w bazie przed wdrożeniem. Zmiany nazw w niewydanych migracjach narzędzie cofa do nazwy z wydania — źródło: zadanie; pełnomocnictwo.
- Nazwy porównuje się bez rozróżniania wielkości liter. Brak schematu po którejkolwiek stronie pasuje do każdego schematu, a niejednoznaczność znaczy „wydanie mapuje” — źródło: zadanie („fałszywe «bezpiecznie»”); `DropColumn` jest tu pisany ręcznie, więc schemat łatwo pominąć.

| Stan | Wynik | Co mówi raport |
|---|---|---|
| Brak `--release-ref` | Error jak dziś | bez zmian; rada wskazuje `--release-ref` |
| Kontekst niepewny | Error jak dziś i nota | dlaczego nie porównano |
| Model wydania mapuje obiekt | **Error** | „release v4.2 (abc1234) still maps it”; gdy kod już go nie używa, a model tak: jak zdjąć go z modelu |
| Obiekt dodała niewydana migracja, a źródła wydania o nim nie wspominają | bez znaleziska, w sekcji wydania | wydanie nie zna tego obiektu |
| Model wydania go nie mapuje, wcześniejszy wydany model mapował, a źródła i surowy SQL migracji o nim nie wspominają | **bez znaleziska**, w sekcji wydania | od której migracji nie jest mapowany i czego nie sprawdzono |
| Jeden z dwóch stanów wyżej, ale nazwa występuje w źródłach wydania albo w surowym SQL wydanych migracji | **Warning** | „the release model does not map it, but the release still mentions it”: do trzech miejsc i liczba pozostałych |
| Żaden wydany model nigdy go nie mapował (np. tabela z surowego SQL) | Error jak dziś | modele nic o nim nie mówią |

  Źródło: zadanie („kiedy wynik może być cichy, kiedy ma być ostrzeżeniem”); próba; pełnomocnictwo.
- „Bez znaleziska” nie znaczy „bez śladu”. Raport dostaje sekcję `Checked against release <ref> (<sha>)` z każdą taką operacją, a na końcu stałe zdanie: nie sprawdzono innych repozytoriów i aplikacji na tej bazie, widoków i procedur utworzonych poza migracjami ani kolumn z `SELECT *` — źródło: zadanie („co raport mówi o tym, czego nie wie”).
- **Przeszukanie źródeł wydania.** Szukane są całe słowa, bez rozróżniania wielkości liter: nazwa kolumny i właściwości, a dla tabeli nazwa tabeli i encji. Przeszukuje się całe drzewo refa poza plikami migracji i snapshotem tego kontekstu. Obejmuje to surowe zapytania, właściwości-cienie, pliki encji, inne konteksty i inne aplikacje w tym samym repo — źródło: zadanie; próba.
- `git grep` działa z `-a` i nie dopasowuje UTF-16, a w tym kodowaniu bywają skrypty `.sql`. Pliki UTF-16 z refa narzędzie dekoduje i przeszukuje samo; gdy któregoś nie da się odczytać, wynik to Warning — źródło: ADR-004, „Consequences”; pełnomocnictwo.
- Nazwa pospolita, np. `Status`, prawie zawsze da Warning. Jest to zamierzone: Warning nie zatrzymuje CLI, a przyczyna jest widoczna — źródło: pełnomocnictwo.
- Surowy SQL wydanych migracji sprawdza się tym samym dopasowaniem całych słów. Pomija się tylko uzupełnienia danych z rady MC0002, które wymieniają starą kolumnę i nic po sobie nie zostawiają. Operacja jest takim uzupełnieniem, gdy **każda** jej instrukcja zaczyna się od `INSERT`, `UPDATE` albo `DELETE`, `#` nie jest czytane jako komentarz, a w całym tekście nie ma słów `CREATE`, `ALTER`, `EXEC`, `EXECUTE`, `CALL`, `MERGE` i `DO` ani komentarzy wykonywalnych MySQL. T-SQL nie wymaga średnika, więc sam początek instrukcji nie wystarcza. Gdy starej migracji nie da się odczytać, wynik to Warning — źródło: rada MC0002; `Rules/Ops.cs` (`IsOwnAdvice` stosuje tę samą ostrożność); pełnomocnictwo.
- To dopasowanie słów, a nie parser SQL ani C#. Zasada z `docs/SPEC.md` §8 dopuszcza je dziś dla MC0009, tylko w celu wykluczenia znaleziska; plan rozszerza ją o wykrycie wątpliwości — źródło: `docs/SPEC.md` §8.
- Ten Warning to Error obniżony z braku pewności, więc nie podlega progowi 10% fałszywych alarmów z ADR-006. Raport korpusu liczy go osobno. Wyjątek zapisują ADR-007 i ADR-006 — źródło: ADR-006, tabela poziomów; pełnomocnictwo.
- **Nadpisania poziomu.** Konfiguracja ustala poziom reguły, a kontekst może go tylko obniżyć: niepotwierdzony werdykt daje najwyżej Warning, a tabela `small` (decyzja 5) najwyżej Info, także przy `"MC0001": "error"`. `none` nadal wyłącza regułę — źródło: `Engine/MigrationAnalyzer.cs` (dziś nadpisanie zastępuje każdy poziom); pełnomocnictwo.
- Kontekst dotyczy jednego wydania. Gdy na bazie działa kilka wersji naraz, raport mówi, że porównano tylko podaną — źródło: pełnomocnictwo.
- **Paczka testowa** dostaje `o.ReleaseRef`. `Assert` nie pokazuje ostrzeżeń, więc wątpliwość byłaby tam niewidoczna. Dlatego `Assert` rzuca wyjątek także wtedy, gdy wynik zawiera niepotwierdzony werdykt wydania, chyba że użytkownik sam obniżył poziom tej reguły poniżej Error. Udany test nie pokazuje też sekcji wydania, więc `o.Report = output.WriteLine` odbiera pełny raport zawsze, a przykład z `o.ReleaseRef` w dokumentacji go używa — źródło: `src/MigrationGuard.Testing/MigrationCheck.cs`; zadanie („fałszywe «bezpiecznie»”); pełnomocnictwo. Zmienia to zdanie z ADR-004, że `Testing` nie ma odpowiednika opcji gita; zapisuje to ADR-007.

**3. Rada i nowa reguła MC0019**
- Rada MC0001 podaje pełną kolejność: (1) usuń właściwość i dodaj migrację; z wygenerowanych operacji usuń tylko `DropColumn`, a gdy kolumna jest wymagana i baza nie ma dla niej wartości domyślnej, wpisz w to miejsce `AlterColumn` z `defaultValue`; (2) wdróż; (3) w następnym wydaniu dodaj pustą migrację i wpisz w niej `DropColumn`. Wygenerowane `DropIndex` i `DropForeignKey` zostają, bo stała wartość domyślna łamałaby unikalność albo klucz obcy (wniosek; mierzy to r5) — źródło: próba.
- **MC0019 „Required column left behind”**: nowa wersja przestaje mapować kolumnę, która zostaje w bazie jako `NOT NULL` bez wartości domyślnej, a encja nadal jest mapowana do tej tabeli. Każdy `INSERT` nowej wersji pada. Gdy migracja zamiast wartości domyślnej dopuszcza `NULL`, reguła też zgłasza, z innym opisem: stara wersja nie odczyta nowych wierszy — źródło: zadanie („kolumna usunięta z modelu, ale jeszcze nie z bazy”); próba.
- Reguła porównuje model analizowanej migracji z modelem poprzedniej. Milczy, gdy: bieżący snapshot zestawu nadal mapuje kolumnę (to ślad po scaleniu gałęzi); poprzedni model miał ją jako opcjonalną; ta albo późniejsza migracja usuwa kolumnę, zmienia jej nazwę albo nadaje wartość domyślną; historia operacji nadała wartość domyślną, wyrażenie obliczane albo identity — źródło: próba.
- Dane reguły: modele analizowanej i poprzedniej migracji oraz bieżący snapshot czyta ten sam czytnik co w decyzji 1, w CLI i w `MigrationCheck`, także bez `--release-ref`. Historię operacji, razem z migracjami z baseline, czyta się dopiero wtedy, gdy jakaś wymagana kolumna znika z modelu. Gdy modelu albo historii nie da się odczytać, reguła nie zgłasza niczego, a nota podaje przyczynę — źródło: `MigrationInfo.cs` (dziś bez modelu); pełnomocnictwo.
- Poziom Error na silniku, na którym laboratorium potwierdzi oba skutki, inaczej Warning. ADR-006 dostaje nowy skutek uzasadniający Error: „psuje wersję, która jest właśnie wdrażana” — źródło: ADR-006; zmierzono tylko PostgreSQL 18.
- Reguła nie wymaga `--release-ref`, bo usterka jest w samej migracji — źródło: pełnomocnictwo.

**4. Raporty i CI**
- `--format` wybiera, co trafia na wyjście; nowe wartości: `json`, `gitlab`, `github`, `azure`, `markdown`. Powtarzalna opcja `--report <format>=<plik>` zapisuje dodatkowe pliki z tego samego przebiegu — źródło: zadanie; pełnomocnictwo.
- `github` i `azure` to raport tekstowy, a po nim polecenia platformy. Format wybiera się jawnie, bez wykrywania środowiska — źródło: pełnomocnictwo.
- Treść pochodzi z analizowanego zestawu, więc każdy znak o znaczeniu dla platformy jest kodowany. Poza poleceniami samego narzędzia na wyjściu nie ma `##vso[` ani `##[` w żadnym miejscu linii, ani `::` jako pierwszych znaków po odstępach. Dotyczy to też formatu `text`, bo i on trafia do logu CI; formaty JSON zapisują `#` jako `\u0023` — źródło: ADR-002 (zestaw jest niezaufany); kod obu agentów.
- GitHub: najwyżej 9 adnotacji danego rodzaju, od najpoważniejszych, a dziesiąta mówi, ile zostało. Pełna lista jest w podsumowaniu (`markdown`), przyciętym przed 1 MiB ze zdaniem o przycięciu — źródło: limity z dokumentacji.
- Azure DevOps nie ma poziomu informacyjnego, więc Info zostaje w tekście i w podsumowaniu — źródło: dokumentacja.
- GitLab: Error → `critical`, Warning → `major`, Info → `info`. `fingerprint` to skrót z kontekstu, reguły, migracji, nazwy operacji i numeru powtórzenia; nie zawiera linii ani treści, więc przeżywa zmianę tekstu reguły. Znalezisko bez pliku w repo nie trafia do pliku GitLaba, o czym mówi ostrzeżenie na stderr; kod wyjścia się nie zmienia — źródło: dokumentacja; ADR-005 (nie wymyślamy ścieżki).
- Pliki z `--report` powstają przy kodach 0 i 1. Przed analizą narzędzie usuwa stary plik pod tą ścieżką, żeby CI nie wgrało poprzedniego wyniku. Przy kodzie 2 powstaje tylko raport `json` (decyzja 7) — źródło: ADR-002 (nieudana analiza nie może wyglądać jak czysta); pełnomocnictwo.
- Kody wyjścia bez zmian: 0, 1, 2 — źródło: `docs/SPEC.md` §4.
- **Akcja GitHub** to `action.yml` w korzeniu tego repo (akcja złożona): `uses: Mefju08/Migration-Guard@v0.10.0`. Instaluje narzędzie z nuget.org do katalogu tymczasowego, uruchamia je raz, tworzy adnotacje, podsumowanie i plik SARIF, i zwraca kod narzędzia. Nie buduje projektu i nie wgrywa SARIF; wgranie to osobny krok, bo wymaga `security-events: write` — źródło: zadanie („nowego repo nie zakładaj”); pełnomocnictwo.
- Wejścia i wyjścia akcji:

| Nazwa | Rodzaj | Domyślnie | Odpowiednik |
|---|---|---|---|
| `assembly` | wejście, wymagane | — | `--assembly` |
| `context` | wejście, wymagane | — | `--context` |
| `config` | wejście | brak | `--config` |
| `baseline-ref` | wejście | brak | `--baseline-ref` |
| `release-ref` | wejście | brak | `--release-ref` |
| `sarif-file` | wejście i wyjście | `migrationguard.sarif` | `--report sarif=…` |
| `exit-code` | wyjście | — | kod narzędzia |

  Puste wejście opcjonalne znaczy „nie podano”, a akcja pisze w logu, że uruchomiła się bez kontekstu wydania — źródło: opcje w `Program.cs`; pełnomocnictwo.
- Akcja instaluje paczkę z własnym `nuget.config`, leżącym obok niej, a nie z konfiguracją analizowanego repo, bo pull request mógłby podmienić źródło paczki. Test akcji podmienia ten plik na katalog z paczką zbudowaną w tym samym przebiegu, więc żadne wejście do tego nie służy — źródło: ADR-004 (repo może być cudze); pełnomocnictwo.
- Wersja narzędzia jest wpisana w `action.yml`, a test pilnuje, że równa się wersji z `Directory.Build.props`. Z refa jej nie odczytamy, bo GitHub zaleca przypinanie akcji do SHA ([akcje](https://docs.github.com/en/actions/how-tos/create-and-publish-actions/manage-custom-actions)) — źródło: dokumentacja; pełnomocnictwo.
- Wejścia akcji trafiają do skryptu przez zmienne środowiska, nie przez wstawienie w `run` — źródło: istniejąca zasada w `README.md` (`BASE_REF`).
- Bez ruchomego tagu `v1`: każdy tag `v*` uruchamia `release.yml`. README pokazuje pełną wersję albo SHA — źródło: `.github/workflows/release.yml`.
- Azure DevOps i GitLab dostają gotowe fragmenty YAML w dokumentacji, bez własnego rozszerzenia — źródło: zadanie („adnotacje”, „format”); pełnomocnictwo.

**5. Katalog tabel**
- Osobny plik wskazany w konfiguracji kluczem `tables`:

```json
{ "measured": "2027-01-10",
  "tables": [ { "schema": "public", "name": "orders", "size": "large" } ] }
```

- Klasy: `small`, `medium`, `large`. Tabela spoza katalogu działa jak `medium`, czyli jak dziś. Plik nie zawiera liczby wierszy ani bajtów: repo ich nie potrzebuje, a klasa zmienia się rzadziej — źródło: zadanie („klasy rozmiaru”); pełnomocnictwo.

| Klasa | Skutek |
|---|---|
| `large` | działają MC0008 i MC0011, jak dziś dla `largeTables` |
| `medium` | zachowanie domyślne |
| `small` | znaleziska, których ryzyko rośnie z tabelą (MC0003–MC0006, MC0012–MC0015), spadają do Info z dopiskiem o klasie i dacie pomiaru |

- Pozostałe reguły (MC0001, MC0002, MC0007, MC0009, MC0010, MC0016–MC0019) i zgłoszenie o błędzie 1712 nie zależą od klasy — źródło: ADR-006 (Error za czas rosnący z tabelą); pomiary z planu `evidence`.
- Przy kluczu obcym liczy się tabela podrzędna, bo to ją silnik sprawdza — źródło: pomiary z planu `evidence`.
- Brak schematu w operacji albo we wpisie pasuje do każdego schematu; przy kilku trafieniach liczy się największa klasa. Ścieżkę z klucza `tables` rozwiązuje się tak jak ścieżkę baseline — źródło: pełnomocnictwo.
- Katalog starszy niż 180 dni przestaje obniżać poziom (`small` działa jak `medium`), a od 150. dnia raport to zapowiada. `large` działa zawsze. `small` bez daty pomiaru albo bez daty sprawdzenia (decyzja 6) działa jak `medium`, a nota to mówi. Data z przyszłości, powtórzona tabela, nieznana klasa i nieznany klucz to błąd konfiguracji, kod 2 — źródło: zadanie („fałszywe «bezpiecznie»”); konwencja `ConfigLoader`; pełnomocnictwo.
- Zapytanie na każdy silnik jest na stronie `docs/table-catalog.md`. Zwraca gotowy dokument z datą, a zespół uruchamia je sam. Progi są w zapytaniu: `small` poniżej 10 MB, `large` od 1 GB, razem z indeksami; zespół może je zmienić — źródło: zadanie; progi: pełnomocnictwo, bez pomiaru.
- `largeTables` i `o.LargeTables` znikają. Stary klucz daje błąd z gotowym zamiennikiem. W kodzie są `o.TableCatalog = "plik"` i `o.Table("orders", TableSize.Large)`; dla `small` trzeba podać datę pomiaru — źródło: zadanie („zamiast listy”); pełnomocnictwo.

**6. Wyjątek na jedną operację**

```csharp
[SafeToRun("MC0003", "Orders ma 200 wierszy", Operation = "Orders.IX_Orders_Total",
    Approval = "https://example.com/changes/123", Expires = "2027-03-01")]
```

- Znalezisko dostaje nazwę operacji (`Diagnostic.Operation`). Raport ją wypisuje, a wyjątek porównuje w całości:

| Operacja | Nazwa |
|---|---|
| tabela | `Tabela` |
| kolumna | `Tabela.Kolumna`; przy zmianie nazwy stara nazwa |
| indeks, klucz, ograniczenie | `Tabela.Nazwa`; `DropIndex` bez tabeli: sama nazwa indeksu |
| surowy SQL | `sql#N`, N to numer surowego SQL w `Up`, od 1 |
| znalezisko o całej migracji | brak nazwy; działa wyjątek bez `Operation` |

  Schemat stoi na początku, gdy migracja go podaje. Gdy ta sama reguła zgłosiła w migracji dwa znaleziska o tej samej nazwie, wyjątek nie wycisza żadnego i jest nota — źródło: zadanie („na jedną operację”); pełnomocnictwo.
- Bez `Operation` wyjątek działa tylko wtedy, gdy reguła zgłosiła w tej migracji jedno znalezisko. Przy większej liczbie nie wycisza niczego, a nota wymienia nazwy do wyboru — źródło: zadanie; pełnomocnictwo.
- `Approval` i `Expires` są opcjonalne. Wymuszenie ich to polityka organizacji, czyli etap 4 — źródło: ograniczenie zadania.
- `Approval` musi być bezwzględnym adresem `http` albo `https`, a `Expires` datą `RRRR-MM-DD`. Zła wartość niczego nie wycisza i jest w nocie — źródło: wzorzec pustego powodu z 0.6.0. Narzędzie adresu nie otwiera — źródło: `docs/SPEC.md` §8, brak sieci.
- Wyjątek działa do końca podanego dnia w UTC. Potem znalezisko wraca z dopiskiem o wygaśnięciu, a od 14 dni przed terminem raport ostrzega — źródło: pełnomocnictwo.
- Wyjątek, do którego nie pasuje żadna operacja, daje notę — źródło: wzorzec pustego powodu.
- Migracji już wdrożonych termin nie dotyczy: pomija je baseline albo `--release-ref` — źródło: ADR-004.
- **Zegar.** Silnik nie czyta zegara: dostaje datę w `AnalysisOptions.Today`. CLI i `MigrationCheck` podają dzisiejszą datę UTC, a `--as-of RRRR-MM-DD` i `o.Today` ją zastępują. Raport podaje datę zawsze, gdy wpłynęła na wynik. Bez daty wyjątek z terminem nie działa — źródło: zadanie („ustal powtarzalność”); `docs/SPEC.md` §8 (analiza bez wejścia i wyjścia). Ten sam kod i ta sama data dają ten sam wynik.

**7. JSON i agenci**
- `--format json` ma pole `schemaVersion` i opis w `docs/schema/report-1.json` ([JSON Schema 2020-12](https://json-schema.org/specification)). W obrębie wersji 1 wolno tylko dodawać pola; usunięcie, zmiana znaczenia albo typu wymaga wersji 2 — źródło: zadanie („stabilny”); pełnomocnictwo.
- Zawartość: wynik (`clean`, `violations`, `failed`), wersja narzędzia, kontekst, provider i wersja, pokrycie, znaleziska (reguła, poziom, migracja, operacja, plik, linia, treść, rada, strona, klasa tabeli, stan wydania), wyjątki ze zgodą i terminem, operacje sprawdzone z wydaniem, noty, błędy odczytu. Bez czasu uruchomienia; kolejność jest stała — źródło: zadanie; pełnomocnictwo.
- Także przy kodzie 2 wyjście jest poprawnym JSON z powodem. Wyjątkiem jest błąd składni wywołania, np. nieznana opcja: wtedy jest tylko stderr i kod 2, bo format nie jest jeszcze znany — źródło: pełnomocnictwo; dziś SARIF przy takim błędzie nie powstaje.
- Raporty przestają podawać gotowy atrybut do wklejenia. Zamiast niego jest odnośnik do strony o wyjątkach, która zaczyna się od zdania, że decyzję podejmuje człowiek — źródło: zadanie (instrukcja dla agentów); stan obecny.
- `docs/agents.md`: jedna strona z fragmentem do skopiowania do `AGENTS.md` ([format](https://agents.md/)). Treść: uruchom narzędzie z `--format json`, zastosuj `safeAlternative`, nie dodawaj `[SafeToRun]`, nie zmieniaj poziomów ani katalogu bez decyzji człowieka, kod 2 to brak wyniku — źródło: zadanie.

**8. Warunki 1.0**
- Wszystkie muszą być spełnione:
  1. wydania 0.9.0 i 0.10.0 są opublikowane, a między ostatnim `1.0.0-rc.N` a `1.0.0` nie ma zmiany publicznego API; każda taka zmiana wymaga następnego rc;
  2. trzy repozytoria spoza kręgu właściciela uruchamiają MigrationGuard w CI;
  3. wdrożenia pilotażowe właściciela działają przez kwartał bez wyłączania reguł;
  4. raport korpusu spełnia progi ADR-006;
  5. publiczne API przeszło przegląd z listy niżej, a paczki pilnuje [sprawdzanie zgodności](https://learn.microsoft.com/en-us/dotnet/fundamentals/apicompat/package-validation/baseline-version-validator) z `1.0.0-rc.1`; w v1 porównanie z 0.10.0 ma jawną listę zamierzonych usunięć;
  6. schemat JSON i format katalogu przetrwały jedno wydanie bez zmiany łamiącej.

  Źródło: 2 i 3: kierunek rozwoju przyjęty przez właściciela 2026-12-21; reszta: pełnomocnictwo.
- Przegląd publicznego API:

| Obszar | Typy | Propozycja |
|---|---|---|
| Zostaje | `SafeToRunAttribute`, `MigrationCheck`, `MigrationGuardException`, `MigrationGuardOptions`, `DbProvider`, `SqlServerEdition` (z e6), `TableSize`, `Severity`, `RuleIds`, `Diagnostic`, `SourceLocation`, `AnalysisResult`, `SuppressedDiagnostic`, `IMigrationRule`, `MigrationInfo`, `AnalysisContext`, `TransactionOperation`, typ wyniku porównania z wydaniem (z r3), `MigrationAnalyzer`, `AnalysisOptions`, `DiagnosticFormatter`, `MigrationLoader` | przejrzeć konstruktory: `MigrationInfo` ma 8 parametrów pozycyjnych, a `Diagnostic` 7, więc każde nowe pole łamie zgodność binarną |
| Do ukrycia (razem z publicznymi członkami, które ich używają: `MigrationGuardOptions.Build()`, `MigrationInfo.Suppressions` i parametr konstruktora) | `BaselineLoader`, `BaselineWriter`, `ConfigLoader`, `MigrationGuardConfiguration`, `ProviderDetector` i `Detection`, `RewriteRisk`, `RuleDocs`, `SafeToRunSuppression`, `UnknownProviderProfile`, `PostgreSqlProfile`, `SqlServerProfile`, `MySqlProfile` | `internal`; `Testing` i `Tool` przez `InternalsVisibleTo`; `Testing` zależy od dokładnie tej samej wersji `Core` już od r4 |
| Do zawężenia | `ProviderProfile` | zostaje typ z nazwą i `ActiveProvider`; ponad 30 członków z tekstami i progami reguł staje się wewnętrznych |
| Kontrakt poza kodem | kody wyjścia, opcje CLI, klucze `migrationguard.json`, format katalogu i baseline, schemat JSON, identyfikatory reguł, składnia `Operation`, wejścia i wyjścia akcji | spisany w `docs/compatibility.md` razem z zasadą, że treść komunikatów nie jest kontraktem |

  Źródło: zadanie („z listą publicznego API do przeglądu”); podział: pełnomocnictwo.
- Po 1.0 nowa reguła i podniesiony poziom nadal wchodzą tylko w wydaniu minor — źródło: `README.md`, „Versioning and support”.

**Przyszłe ADR** (powstają w podanych etapach)
- ADR-007 „Release context” (r3): model z ostatniej wydanej migracji potwierdzony snapshotem, osobny kontekst ładowania, werdykty i poziomy, git w `Testing`; zmienia zdanie ADR-004.
- ADR-008 „Exceptions and time” (p1): nazwa operacji jako adres wyjątku, wygasanie, data podawana z zewnątrz.
- ADR-009 „Machine-readable output” (p2): wersjonowanie JSON, `fingerprint`, kodowanie poleceń platform.
- ADR-010 „Public API of 1.0” (v1): co jest kontraktem, wspólna wersja paczek.

## Zmiany

**0.9.0**
- Odczyt wydania: git, snapshot, model i surowy SQL wydanych migracji — nowy katalog `src/MigrationGuard.Core/Release/`, `src/MigrationGuard.Tool/GitBaseline.cs` (proces gita przenosi się do `Core`, używają go oba pakiety), nowy `src/MigrationGuard.Tool/ReleaseModelLoadContext.cs`.
- Wiele raportów z jednego przebiegu, `github`, `azure`, `markdown` — `src/MigrationGuard.Tool/`, nowy `docs/ci.md`.
- Werdykty, sekcja raportu, `--release-ref` — `Rules/DropColumnOrTableRule.cs`, `Rules/RenameRule.cs`, `AnalysisContext.cs`, `Engine/`, `DiagnosticFormatter.cs`, `src/MigrationGuard.Tool/`, `docs/rules/MC0001.md`, `MC0002.md`, `docs/SPEC.md`, `docs/adr/`.
- `o.ReleaseRef` i `o.Report` — `Configuration/MigrationGuardOptions.cs`, `src/MigrationGuard.Testing/MigrationCheck.cs`.
- MC0019 i nowa rada MC0001 — nowa reguła w `Rules/`, `RuleIds.cs`, `RuleDocs.cs`, `Engine/MigrationAnalyzer.cs`, `docs/rules/`, `tests/MigrationGuard.LockLab/`, ADR-006.
- Pomiar na korpusie — `tools/MigrationGuard.Corpus/`, `docs/evidence/corpus-report.md`.

**0.10.0**
- `Diagnostic.Operation`, nowe pola `[SafeToRun]`, data — `src/MigrationGuard.Annotations/`, `src/MigrationGuard.Core/`, `src/MigrationGuard.Testing/`, `src/MigrationGuard.Tool/`, nowy `docs/exceptions.md`.
- `json`, `gitlab`, schemat, instrukcja dla agentów — `src/MigrationGuard.Tool/`, nowe `docs/schema/report-1.json`, `docs/agents.md`.
- Katalog tabel — `src/MigrationGuard.Core/Configuration/`, `AnalysisContext.cs`, reguły blokad, `tools/MigrationGuard.Corpus/`, `tests/MigrationGuard.LockLab/`, nowy `docs/table-catalog.md`.
- Akcja — nowe `action.yml` i jego `nuget.config`, `.github/workflows/action.yml`.

**1.0**
- Przegląd API, `docs/compatibility.md`, sprawdzanie zgodności paczek — `src/`, `Directory.Build.props`.

**Zmiany łamiące do not wydań:** `largeTables` i `o.LargeTables` znikają; wyjątek bez `Operation` nie obejmuje kilku znalezisk naraz; MC0019 i niepotwierdzony werdykt w `Assert` mogą przerwać build; raport nie podaje gotowego atrybutu; w v1 znika część publicznych typów.

## Przepływ

```mermaid
flowchart TD
    A[Zestaw z migracjami]:::old --> B[Operacje niewydanych migracji]:::old
    R["--release-ref"]:::add --> I[Identyfikatory migracji na refie]:::old
    I --> L[Ostatnia wydana migracja]:::add
    L --> M[TargetModel, czytany z EF Core użytkownika]:::add
    R --> S[Snapshot na refie, jako tekst]:::add
    M --> Q{Snapshot = Designer?}:::add
    S --> Q
    R -->|ref nieznany, brak gita| X[Kod 2]:::old
    Q -->|nie albo nie da się odczytać| U[Error jak dziś i nota: kontekst niepewny]:::add
    Q -->|tak| V{Wydanie mapuje obiekt?}:::add
    B --> V
    V -->|tak| E[Error: wydanie tego używa]:::chg
    C[Bez znaleziska, w sekcji wydania]:::add
    V -->|nie, dodany po wydaniu| G
    V -->|nie, kiedyś mapował| G{Źródła albo SQL migracji wspominają nazwę?}:::add
    G -->|tak| W[Warning z miejscami]:::add
    G -->|nie| C
    V -->|nigdy nie mapował| E2[Error jak dziś]:::old
    classDef add fill:#d7f5dd,stroke:#2e7d32,color:#000
    classDef chg fill:#fff3cd,stroke:#b8860b,color:#000
    classDef old fill:#eeeeee,stroke:#777777,color:#000
```

Legenda: zielone — nowe, żółte — zmienione, szare — bez zmian.

## Etapy

Każdy etap to osobny PR z własnym plikiem `docs/plans/release-context/run-log-<etap>.md`. Etapy e… i c… są z planu `evidence`.

**Wydanie 0.9.0**
- r1: odczyt wydania bez zmiany zachowania narzędzia: git w `Core` jako typy wewnętrzne, porównanie snapshotu, czytnik modelu, przeszukanie źródeł — pliki: `src/MigrationGuard.Core/Release/`, `src/MigrationGuard.Core/MigrationGuard.Core.csproj`, `src/MigrationGuard.Tool/GitBaseline.cs`, `src/MigrationGuard.Tool/ReleaseModelLoadContext.cs`, nowe `tests/MigrationGuard.ReleaseFixtures/`, `tests/MigrationGuard.Tool.Tests/`, `MigrationGuard.sln` — zależy od: brak
- r2: `--report`, formaty `github`, `azure` i `markdown`, bezpieczne wyjście w logu CI — pliki: `src/MigrationGuard.Tool/Program.cs`, `RunOptions.cs`, `ToolRunner.cs`, `ConsoleReport.cs`, nowe pliki raportów w `src/MigrationGuard.Tool/`, `tests/MigrationGuard.Tool.Tests/`, `docs/ci.md` — zależy od: brak
- r3: werdykty MC0001 i MC0002, `--release-ref`, sekcja raportu, ADR-007 i zmiana ADR-004 i ADR-006, opis r2 w SPEC — pliki: `src/MigrationGuard.Core/`, `src/MigrationGuard.Tool/`, `docs/rules/`, `docs/SPEC.md`, `docs/adr/`, `tests/` — zależy od: r1, r2, opublikowane 0.8.0 (c5)
- r4: `o.ReleaseRef` i `o.Report`, zależność `Testing` od dokładnej wersji `Core` — pliki: `src/MigrationGuard.Core/Configuration/`, `src/MigrationGuard.Core/MigrationGuard.Core.csproj`, `src/MigrationGuard.Testing/`, `docs/SPEC.md`, `tests/` — zależy od: r3
- r5: MC0019, rada MC0001, pomiar zapisu i odczytu na trzech silnikach — pliki: `src/`, `docs/rules/`, `docs/SPEC.md`, `docs/adr/`, `docs/evidence/`, `tests/` — zależy od: r4
- r6: korpus: odczyt modeli wszystkich kontekstów i werdykty przy założeniu, że wydanie to poprzednia migracja — pliki: `tools/MigrationGuard.Corpus/`, `tools/MigrationGuard.Corpus.Tests/`, `docs/evidence/corpus-report.md` — zależy od: r5
- r7: README, nota i wydanie 0.9.0 — pliki: `README.md`, `docs/NOTES.md`, `docs/releases/v0.9.0.md`, `Directory.Build.props` — zależy od: r6

**Wydanie 0.10.0**
- p1: `Diagnostic.Operation` we wszystkich regułach, wyjątek na operację, data, ADR-008 — pliki: `src/`, `docs/exceptions.md`, `docs/SPEC.md`, `docs/adr/`, `tests/` — zależy od: opublikowane 0.9.0 (r7)
- p2: `json`, `gitlab`, schemat, instrukcja dla agentów, koniec gotowego atrybutu w raporcie, ADR-009 — pliki: `src/MigrationGuard.Tool/`, `src/MigrationGuard.Core/DiagnosticFormatter.cs`, `docs/schema/`, `docs/agents.md`, `docs/ci.md`, `docs/SPEC.md`, `docs/adr/`, `tests/` — zależy od: p1
- p3: katalog tabel — pliki: `src/`, `docs/table-catalog.md`, `docs/rules/`, `docs/evidence/`, `docs/SPEC.md`, `corpus/README.md`, `tools/MigrationGuard.Corpus/`, `tools/MigrationGuard.Corpus.Tests/`, `tests/` — zależy od: p2
- p4: akcja GitHub i jej testy — pliki: `action.yml`, `nuget.config` akcji, `.github/workflows/action.yml`, `docs/ci.md`, nowy plik w `tests/MigrationGuard.Tool.Tests/` — zależy od: p2
- p5: README, nota i wydanie 0.10.0 — pliki: `README.md`, `docs/NOTES.md`, `docs/releases/v0.10.0.md`, `Directory.Build.props`, `action.yml` — zależy od: p3, p4

**Wydanie 1.0**
- v1: przegląd API, ADR-010, sprawdzanie zgodności paczek, wydanie `1.0.0-rc.1` — pliki: `src/`, `docs/compatibility.md`, `docs/adr/`, `Directory.Build.props`, `action.yml`, `tests/`, `docs/releases/` — zależy od: opublikowane 0.10.0 (p5)
- v2: wydanie `1.0.0` — pliki: `README.md`, `docs/releases/v1.0.0.md`, `Directory.Build.props`, `action.yml` — zależy od: v1 i warunków z decyzji 8

**Co może ruszyć od razu, równolegle z planem `evidence`**

| Etap | Równolegle z | Wspólne pliki i zasada |
|---|---|---|
| r1 | e5b, e6, e7, c3, c4, c5, r2 | `MigrationGuard.sln` z c3: po jednej linii, drugi w kolejności robi zwykły merge `origin/master`, bo historii nie przepisujemy. `tests/MigrationGuard.Tool.Tests/`: nowe testy tylko w nowych plikach |
| r2 | e5b, e6, e7, c3, c4, c5, r1 | `tests/MigrationGuard.Tool.Tests/`: jak wyżej, a wspólne pliki pomocnicze zmienia tylko r2. `docs/SPEC.md` zmienia dopiero r3, bo e6 też go edytuje. Runner korpusu woła `ToolRunner`, więc bez zmian zostają `Run`, istniejące pola `RunOptions` i wypisywanie błędów odczytu na stderr przy `sarif` |
| p4 | p3 | brak wspólnych; p3 nie zmienia `docs/ci.md` |

Pozostałe etapy idą po kolei, bo zmieniają te same reguły albo raporty. r3 i p1 czekają na opublikowanie poprzedniego wydania, żeby zmiana łamiąca nie weszła do niego bez noty. r1 niczego nie zmienia dla użytkownika. r2 może zostać scalony przed tagiem 0.7.0 albo 0.8.0; wtedy trzeba go dopisać do noty tamtego wydania.

Kroki właściciela:
1. Merge PR, tagi `v0.9.0`, `v0.10.0`, `v1.0.0-rc.1`, `v1.0.0` i publikacja szkiców Release.
2. Opcjonalnie Marketplace. Bez tego akcja działa tak samo przez `uses: Mefju08/Migration-Guard@<wersja>`, tylko nie ma jej w wyszukiwarce. Do publikacji trzeba przyjąć umowę, mieć 2FA i zaznaczyć publikację przy wydaniu. Dokumentacja mówi, że repo ma zawierać tylko pliki akcji, a nasze ma też kod narzędzia. Jeżeli GitHub odmówi albo właściciel chce trzymać się tego zalecenia, zakłada osobne publiczne repo z samym `action.yml`, który woła akcję stąd.
3. Przed v2: potwierdzenie warunków 2 i 3 z decyzji 8. Repo nie wymienia nazw wdrożeń.

## Edge cases

**Wydanie**
- `--release-ref` wskazuje commit bez migracji tego kontekstu → kontekst niepewny z notą; to może być pierwsze wydanie albo zły ref — źródło: decyzja 1.
- Wydana migracja nie istnieje w bieżącym zestawie (sklejona historia) → kontekst niepewny; po pierwszym wydaniu po sklejeniu działa znowu — źródło: decyzja 1.
- Niewydana migracja ma wcześniejszą datę niż ostatnia wydana → jest analizowana, a modelem wydania pozostaje ostatnia wydana — źródło: ADR-004 (o przynależności decyduje identyfikator).
- Ref wskazuje bieżący commit → wszystkie migracje pominięte; nota i liczniki to pokazują — źródło: ADR-004.
- Kolumna dodana i usunięta w niewydanych migracjach → bez znaleziska, w sekcji wydania; gdy źródła wydania wymieniają jej nazwę, Warning — źródło: decyzja 2.
- Po wydaniu `StopUsingBio` ktoś przywrócił właściwość w kodzie bez migracji → model nie mapuje, ale plik encji wymienia nazwę, więc Warning. Dlatego przeszukiwania nie wolno zawęzić tak, żeby pominęło pliki encji — źródło: decyzja 2.
- Starszy wydany model ma `Customers` bez schematu, nowszy z `HasDefaultSchema("public")`, a `DropColumn` nie podaje schematu → pasuje do `public.Customers`, więc Error, jeżeli wydanie mapuje kolumnę — źródło: decyzja 2.
- Zmiana nazwy jest scalona do `main` i pominięta przez `--baseline-ref`, a wydanie jej nie ma → narzędzie czyta ją jako historię i cofa nazwę — źródło: decyzja 1.
- `--release-ref ""` z nieustawionej zmiennej CI → kod 2 — źródło: ADR-004.
- Niewydana migracja A zmienia `Total` na `Amount`, a B usuwa `Amount` → oba Error, bo wydanie mapuje `Total` — źródło: decyzja 2.
- Tabela jest w modelu z `ExcludeFromMigrations` → jest mapowana, więc Error — źródło: decyzja 2.
- Encja mapowana tylko do widoku → nie liczy się jako użycie tabeli — źródło: próba.
- Dwa snapshoty pasują do nazwy kontekstu → kontekst niepewny — źródło: decyzja 1.
- Katalog użytkownika nie ma EF Core (biblioteka bez zależności) → operacje czytają się jak dziś, model nie, kontekst niepewny — źródło: decyzja 1.
- Częściowy klon bez plików wydania → kod 2 — źródło: ADR-004.
- Podmoduły gita nie są przeszukiwane → mówi o tym opis opcji — źródło: `git grep` na drzewie refa.

**MC0019**
- Usunięta cała encja, tabela zostaje → milczy, bo nikt nie wstawia wierszy — źródło: decyzja 3.
- Ta sama niewydana seria zdejmuje kolumnę z modelu i ją usuwa → milczy MC0019, zgłasza MC0001 — źródło: decyzje 2 i 3.
- Migracji z historii nie da się odczytać → brak znaleziska i nota, bo wartość domyślna jest nieznana — źródło: decyzja 3.

**Raporty**
- Brak znalezisk → GitLab dostaje `[]` — źródło: format wymaga tablicy.
- Dwa razy ten sam plik w `--report` albo nieznany format → kod 2 przed analizą — źródło: konwencja `ToolRunner`.
- Nie da się zapisać raportu → kod 2 — źródło: ADR-002.
- Nazwa tabeli z `%`, `]`, nową linią albo `::` → zakodowana; nie tworzy polecenia — źródło: decyzja 4.

**Wyjątki i data**
- `Expires` równe dacie sprawdzenia → jeszcze działa — źródło: decyzja 6.
- Dwa wyjątki dla tej samej operacji, jeden wygasły → działa ważny — źródło: decyzja 6.
- Własna reguła bez `Operation` w znalezisku → wyjątek tylko bez `Operation` i tylko dla jednego znaleziska — źródło: decyzja 6.
- `--as-of` z przyszłości → dozwolone, żeby sprawdzić, co wygaśnie; data jest w raporcie — źródło: decyzja 6.

**Katalog**
- Ta sama nazwa w dwóch schematach, `small` i `large`, a operacja bez schematu → `large` — źródło: decyzja 5.
- Tabela utworzona w tej samej migracji → reguły blokad milczą jak dziś, katalog nie ma znaczenia — źródło: plan `evidence`, decyzja 4.

## Przykłady

- Wydanie z `Customers.Bio` w modelu, migracja `DropColumn("Bio")` → `MC0001 error`, „release v4.2 … still maps it” (próba)
- Wydanie z migracją `StopUsingBio` (bez `DropColumn`), następna migracja `DropColumn("Bio")`, nikt nie wspomina `Bio` → kod 0, sekcja wydania z `StopUsingBio` (próba)
- To samo, a `src/Report.cs` w wydaniu ma `SELECT id, bio FROM …` → `MC0001 warning` z `src/Report.cs:1`, kod 0 w CLI, wyjątek w `Assert` (próba przeszukania; decyzja 2)
- `StopUsingBio` i `DropBio` w jednym wydaniu → `MC0001 error` (próba: model sprzed `StopUsingBio` ma kolumnę)
- `StopUsingBio` scalone do `main`, na produkcji starsze wydanie; `--release-ref v4.2 --baseline-ref origin/main` → `MC0001 error` (decyzja 1)
- Kolumna `Phone` z równoległej gałęzi, wydana; ostatnia wydana migracja z drugiej gałęzi; `DropColumn("Phone")` → `MC0001 error` i nota o niezgodnym snapshocie, a nie cisza (próba)
- `RenameColumn("Total" → "Amount")`, wydanie mapuje `Total` → `MC0002 error` (próba)
- `DropTable("LegacyAudits")`, wydanie mapuje encję → `MC0001 error` (próba)
- `UPDATE Customers SET … EXEC('CREATE VIEW v AS SELECT Bio …')` bez średnika w wydanej migracji → nie jest uzupełnieniem danych, więc Warning, a nie cisza (decyzja 2)
- EF Core 9, `--release-ref v4.2 --baseline-ref origin/main`, zmiana schematu na `main`, zmiana danych na gałęzi → MC0007 traktuje je jako jedną transakcję (decyzja 1)
- `"MC0001": "error"` w konfiguracji i niepotwierdzony werdykt → Warning; `"MC0001": "warning"` i ten sam werdykt w `Assert` → bez wyjątku (decyzja 2)
- `StopUsingBio` bez zmiany wymaganej kolumny utworzonej w `CreateTable` → `MC0019 error` na PostgreSQL (próba: 23502)
- `StopUsingBio` z `AlterColumn(nullable: true)` → `MC0019 error`: stara wersja nie odczyta nowych wierszy (próba: `InvalidCastException`); z `defaultValue: ""` → brak znaleziska (próba)
- Tabela `x ##vso[task.setvariable variable=a]b` w treści znaleziska → na wyjściu nie ma ciągu `##vso[` (kod agenta Azure DevOps)
- `StopUsingPhone`, gdy `Phone` dodał `AddColumn` z `defaultValue: ""` → brak MC0019 (próba: baza ma `DEFAULT ''`)
- 14 błędów, `--format github` → 9 adnotacji `error` i dziesiąta „5 more findings” (limit z dokumentacji)
- `[SafeToRun("MC0003", "…", Expires = "2027-03-01")]`, `--as-of 2027-03-01` → wyciszone; `--as-of 2027-03-02` → znalezisko wraca (decyzja 6)
- Migracja z dwoma indeksami i `[SafeToRun("MC0003", "…")]` bez `Operation` → oba znaleziska i nota z dwiema nazwami (decyzja 6)
- `CreateIndex` na tabeli `small`, katalog sprzed 30 dni → `MC0003 info`; sprzed 200 dni → `MC0003 error` i nota (decyzja 5)
- `{"largeTables": ["users"]}` → kod 2 z treścią wpisu katalogu (decyzja 5)

## Opcje architektoniczne

Drivery: brak fałszywego „bezpiecznie”; brak parsera C# i SQL; działanie na EF Core 8–11 bez wydania narzędzia na każdą wersję.

**Skąd model wydania**

| Wariant | Koszt i ryzyko |
|---|---|
| Bez zmiany | Zerowy koszt; poprawny koniec expand/contract nadal zatrzymuje wdrożenie |
| A. `TargetModel` potwierdzony snapshotem z gita (wybrany) | Średni; wymaga historii gita. Ręczne formatowanie snapshotu daje „niepewny” |
| B. Sam `TargetModel` | Najmniejszy; fałszywe „bezpiecznie” po scaleniu gałęzi (próba) |
| C. Zestaw z poprzedniego wydania | Drugi build w każdym pipeline |
| D. Plik z modelem, zapisywany przez zespół przy wydaniu | Dokładny także dla kodu wydanego bez migracji; dochodzi ręczny krok, o którym łatwo zapomnieć, a nieaktualny plik daje fałszywe „bezpiecznie” |

**Odczyt modelu z nowszego EF Core w CLI**

| Wariant | Koszt i ryzyko |
|---|---|
| Bez zmiany: EF Core 8 narzędzia | Część modeli EF 10 i 11 jest nieczytelna (próba) |
| A. Osobny kontekst z EF Core użytkownika (wybrany) | Mały; druga kopia `Core` w pamięci |
| B. Narzędzie z inną wersją EF Core na każdy framework | Wydanie przy każdym nowym EF Core; zestaw z EF 8 na komputerze z .NET 11 trafiłby na EF 11 |

**Gdzie mieszka akcja**

| Wariant | Koszt i ryzyko |
|---|---|
| Brak akcji: YAML w README | Każdy zespół utrzymuje własne kroki |
| A. Korzeń tego repo (wybrany) | Jedna wersja narzędzia i akcji, jeden PR; otwarta droga do Marketplace |
| B. Osobne repo | Zgodne z zaleceniem GitHuba, ale drugi cykl wydań i krok właściciela przy każdym wydaniu |

Koszt odwrócenia: opcje CLI i schemat JSON można zmieniać do 1.0; adres akcji jest trudny do zmiany od pierwszego użytkownika.

## Poza zakresem

- Polityka wspólna dla repozytoriów, wymuszona zgoda i termin, raport audytowy — etap 4.
- Ocena wszystkich migracji od wydania jako jednej zmiany i śledzenie niedokończonych expand/contract — etap 5.
- Model wydania w innych regułach (np. MC0004: stara wersja może zapisać `NULL`) — wymaga osobnego dowodu; r6 policzy, jak często to występuje.
- Kilka działających wydań naraz (`--release-ref` podany wielokrotnie) — brak zgłoszeń; raport mówi, z czym porównano.
- Wykrywanie, że kod wydania nie używa kolumny, którą model mapuje — wymaga uruchomienia aplikacji; wynik to fałszywy alarm, na który jest wyjątek. Odwrotny przypadek łapie przeszukanie źródeł.
- Rozszerzenie Azure DevOps i szablon GitLab CI/CD Catalog — wystarczą fragmenty YAML.
- Porównanie z innymi narzędziami w README — decyzja właściciela.

## Weryfikacja

- Każdy etap: `dotnet build MigrationGuard.sln -c Release` bez ostrzeżeń, `dotnet test MigrationGuard.sln -c Release` zielone, z liczbą przebiegów.
- r1: testy na prawdziwych repozytoriach gita w katalogu tymczasowym. Fixture'y EF Core 8, 9, 10 i 11 powtarzają tabelę prób, w tym scalenie dwóch gałęzi i model z JSON z EF 10 i 11. Wyjście narzędzia przed etapem i po nim jest identyczne.
- r3: każdy wiersz tabeli werdyktów przez CLI, na każdej wersji EF Core. Celowe wyłączenie porównania snapshotu daje czerwony test dla scalonych gałęzi, a wyłączenie przeszukania źródeł czerwony test dla właściwości przywróconej bez migracji. Osobne testy: plik `.sql` w UTF-16, identyfikator migracji jako stała, brak schematu. Pomiar czasu na historii 500 migracji zapisany w Run log.
- r4: `Assert` i `Analyze` z tym samym wydaniem; uruchomienie z katalogu `bin`; brak gita daje czytelny wyjątek. Test czyta zależność `[x.y.z]` ze zbudowanej paczki `Testing`.
- r5: laboratorium wykonuje na PostgreSQL, MySQL i SQL Server zapis nową wersją i odczyt tego wiersza starą, dla kolumny bez zmiany, z `NULL` i z wartością domyślną, także z indeksem unikalnym i kluczem obcym; wynik ustala poziom i radę. Rada wykonana jako dwa wydania: na każdym etapie stara i nowa wersja zapisują i odczytują.
- r6: wszystkie konteksty korpusu mają odczytany model albo zapisany powód. Raport podaje, ile usunięć byłoby Error, Warning i bez znaleziska. Przebieg tylko w GitHub Actions, według zasad `corpus/README.md`.
- r2: wyjście przepuszczone przez prawdziwy przebieg GitHub Actions na PR tego etapu: adnotacje przy linii i podsumowanie. Azure DevOps: test tekstu według dokumentacji; prawdziwego pipeline nie ma, co mówi `docs/ci.md`.
- p1: testy z podaną datą; test, że `src/MigrationGuard.Core/` nie czyta zegara.
- p2: każdy raport testów przechodzi walidację schematem; dwa uruchomienia dają identyczne bajty; plik GitLaba bez BOM. W prawdziwym GitLabie nie sprawdzono, jeżeli nie będzie dostępu do projektu; mówi o tym Run log.
- p3: zapytania uruchomione w kontenerach laboratorium na trzech silnikach, a ich wynik wczytany przez narzędzie; drugi przebieg korpusu daje te same liczby co z `largeTables`.
- p4: workflow wywołuje akcję przez `uses: ./` na fixture'ach z paczką zbudowaną w tym samym przebiegu: kod 0, 1 i 2, adnotacje, wejścia ze znakami specjalnymi powłoki.
- v1: sprawdzanie zgodności paczek wykrywa celowo usunięty publiczny członek.

## Ryzyka

- Użytkownik poda ref nowszy niż działająca wersja i dostanie fałszywe „bezpiecznie” → raport zawsze podaje ref, SHA i ostatnią migrację, a opis opcji i README pokazują przykład z tagiem produkcji. Narzędzie nie może tego sprawdzić bez połączenia z bazą.
- Inna aplikacja z innego repo używa kolumny → narzędzie tego nie widzi; mówi to stałe zdanie w sekcji wydania.
- Warning dla pospolitych nazw będzie częsty → r6 mierzy udział; jeżeli większość potwierdzonych usunięć kończy się Warning, ADR-007 zawęża przeszukiwane pliki, ale nie o pliki z kodem i SQL.
- Zespół formatuje snapshot albo zmienia przestrzenie nazw → kontekst niepewny do następnego wydania, czyli Error jak dziś.
- Próby modelu z JSON w typach złożonych EF 10 i 11 nie wykonano → r1 dodaje ten kształt; nieznane mapowanie znaczy „niepewny”.
- Zależność od dokładnej wersji `Core` przy `ProjectReference` nie jest domyślnym zachowaniem `dotnet pack` (wniosek, niesprawdzone) → r4 zaczyna od tego; bez niej niezgodne wersje paczek padłyby dopiero w czasie działania.
- Druga kopia `Core` w osobnym kontekście może nie działać z niezwykłym układem zależności → kontekst niepewny, operacje bez zmian; r6 sprawdza to na korpusie.
- Wyjątek albo katalog wygaśnie i build zrobi się czerwony bez zmiany kodu → zapowiedź 14 i 30 dni wcześniej, `--as-of`, data w raporcie.
- Progi 10 MB i 1 GB nie mają pomiaru → są w zapytaniu zespołu; strona mówi, że to punkt wyjścia.
- Limit 50 adnotacji na zadanie pochodzi z dokumentu w repo `actions/toolkit`, a nie z docs.github.com → jeden krok i tak daje najwyżej 30.
- Zmiana wszystkich reguł w p1 zderzy się z równoległą pracą nad regułami → p1 startuje po r6 i c4, bez innych etapów w `src/`.
- Warunki 2 i 3 dla 1.0 zależą od ludzi spoza projektu → do tego czasu wychodzą wydania 0.x albo `rc`.

## Run log

- 2026-12-22: plan napisany przez /spec w podsesji orkiestratora na `master` `695219a`. Pytań do właściciela nie było: rozstrzyga pełnomocnictwo z 2026-12-21.
- 2026-12-22: próby na własnych projektach poza repo: EF Core 8.0.11, 9.0.4, 10.0.4 i 11.0.0 z Npgsql, PostgreSQL 18 (zachowanie aplikacji), PostgreSQL 15 i 18 oraz MySQL 9.7 (zapytania katalogu), fixture'y tego repo (odczyt modelu pięciu providerów).
- 2026-12-22: recenzja plan-reviewer: 24 uwagi, wszystkie uwzględnione. Pytanie o odczyt `NULL` przez starą wersję rozstrzygnęła dodatkowa próba na EF Core 8–11 i PostgreSQL 18: rada z dopuszczeniem `NULL` była błędna, zastąpiła ją wartość domyślna w bazie. Miejsce, w którym agenci CI szukają poleceń, sprawdzono w ich kodzie źródłowym.
- 2026-12-22: claims-checker potwierdził 23 z 23 twierdzeń o GitHub, Azure DevOps, GitLab, EF Core, .NET, AGENTS.md i JSON Schema.
- 2026-12-22: nie sprawdzono: zapisu i odczytu po zdjęciu kolumny z modelu na MySQL i SQL Server, wartości domyślnej przy indeksie unikalnym i kluczu obcym, zależności paczki od dokładnej wersji `Core`, zapytania katalogu na SQL Server, typów złożonych w JSON, wartości domyślnej po `AddColumn` na EF Core 11, modeli projektów z korpusu, działania poleceń w prawdziwym Azure DevOps i GitLabie, przyjęcia repo do Marketplace.
