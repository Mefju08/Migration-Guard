# Run log — r1 (odczyt wydania)

- 2026-12-22: branch `feat/release-context-r1` od brancha planu (`bf535e5`), bo PR z planem nie był jeszcze scalony. Narzędzie i jego wyjście bez zmian; nowe klasy w `src/MigrationGuard.Core/Release/` są wewnętrzne i produkt ich jeszcze nie woła. Podłącza je r3.
- 2026-12-22, fixture'y: `tests/MigrationGuard.ReleaseFixtures/` to jeden zestaw kontekstów i cztery projekty, po jednym na wersję EF Core (8.0.34, 9.0.23, 10.0.16, 11.0.1). Migracje wygenerował `dotnet ef` każdej wersji; ręcznie zmieniono tylko te dwie, które plan każe poprawiać ręcznie (`StopUsingBio`, `DropBio`). `ParallelContext` powstał ze scalenia dwóch gałęzi w gicie: w EF Core 8–10 bez konfliktu, w EF Core 11 z konfliktem na `LastMigrationId`.
- 2026-12-22, wynik czytnika modelu. Model każdej migracji porównano ze schematem, który budują operacje, razem z tym, czy kolumna dopuszcza `NULL`:

| EF Core | Migracje `ReleaseFixtures` | Różnice |
|---|---|---|
| 8, 9, 10, 11 | po 11 na wersję | te same dwie, zamierzone: kolumna zdjęta z modelu, a jeszcze nie z bazy (`StopUsingBio`), i kolumna z drugiej gałęzi (`AddRemarks`) |

  Pozostałe fixture'y repo z modelami (Npgsql z EF Core 8, 10 i 11, aplikacja web, trzej dostawcy MySQL) nie mają różnic. SQL Server nie ma w repo fixture'a z wygenerowanym modelem, więc testy tego etapu go nie obejmują; odczytała go próba z planowania.
- 2026-12-22, typ złożony w JSON (EF Core 10 i 11, kształt nieobjęty próbami planu): odczytywany poprawnie. Sprawdzone: wymagany, opcjonalny, kolekcja jako osobna kolumna, kolekcja wewnątrz dokumentu, na typie pochodnym we wspólnej tabeli (dopuszcza `NULL`) i w tabeli własnej (wymagany). Kolumna dokumentu ma w modelu adnotację tylko na najbardziej zewnętrznym typie.
- 2026-12-22, różnice od planu i powody:
  - **źródła przeszukuje własny kod, a nie `git grep`.** Plan przewidywał `git grep`, a dla plików UTF-16 osobny odczyt. Treść wszystkich plików idzie teraz jednym `git cat-file --batch`, a całe słowa dopasowuje jedna metoda, wspólna z surowym SQL. Dzięki temu wynik nie zależy od `.gitattributes`, ustawień gita ani kodowania, działa też UTF-16 bez znacznika, a wielkość liter jest pomijana także poza ASCII. Koszt: 400 MB i 20 000 plików to około 9 s, `git grep` potrzebuje 2 s;
  - plik powyżej 100 MB nie jest przeszukiwany i trafia na listę nieodczytanych (w r3: Warning). Większego pliku GitHub nie przyjmuje;
  - **surowy SQL dzieli się na każdym średniku**, także w cudzysłowie i komentarzu, a nie wspólnym skanerem z `Rules/Ops.cs`, bo ten plik zmienia równolegle inna sesja. Skutek jest ostrożny: uzupełnienie danych poprzedzone komentarzem albo ze średnikiem w tekście liczy się jako wzmianka. Można to złagodzić w r3;
  - przeszukanie pomija tylko pliki nazwane identyfikatorem migracji i snapshot. Plik z migracją o innej nazwie może zawierać też kod aplikacji, więc jest przeszukiwany;
  - gdy na wydaniu jest kilka snapshotów kontekstów o tej samej nazwie, liczy się ten z katalogu ostatniej migracji. Plan tego nie rozstrzygał;
  - encja posiadana z tabeli właściciela nie jest wymieniana przy tabeli. Ten sam typ, np. `Address`, bywa w wielu tabelach i dawałby fałszywe wzmianki przy usuwaniu jednej z nich;
  - `.gitignore` ukrywał katalog `Release/` jako wynik budowania, więc dostał wyjątek dla `src/MigrationGuard.Core/Release/`. Tego pliku nie było na liście planu;
  - w planie przy wspólnym `MigrationGuard.sln` jest teraz zwykły merge zamiast rebase.
- 2026-12-22, dla r3:
  - limit dwóch minut na proces gita obejmuje też samo przeszukanie. Repozytorium rzędu kilku gigabajtów może go przekroczyć; r3 ustala, czy to kontekst niepewny, czy kod 2;
  - nie są przeszukiwane podmoduły, treść za wskaźnikami Git LFS ani nazwy spoza ASCII w plikach ze stroną kodową (np. Windows-1250). Raport ma o tym mówić;
  - ścieżki z wydania trafią do raportów, więc kodowanie poleceń CI z decyzji 4 ma objąć także je.
- 2026-12-22, przegląd (`code-review`, poziom high): 9 uwag, 8 poprawionych, każda z testem tam, gdzie zmienia zachowanie:
  - wymagana kolumna typu złożonego na typie pochodnym z własną tabelą (TPT, TPC) była odczytywana jako opcjonalna;
  - `submodule.recurse = true` w ustawieniach gita przerywało odczyt błędem 128;
  - nieznane odwzorowanie wewnątrz typu złożonego nie było wykrywane;
  - pominięty w przeszukaniu był cały plik z migracją, także z kodem aplikacji obok;
  - bez zmiany: limit czasu opisany wyżej, bo decyzja należy do r3.
- 2026-12-22, `security-review` (argumenty gita z danych użytkownika): bez podatności. Z uwag pobocznych poprawiona jedna: ścieżka ze znakiem nowej linii kończyła się nieczytelnym wyjątkiem.
- 2026-12-22, porządki (`simplify`): repozytorium i jego commit to dwie klasy (`GitRepository`, `GitCommit`), więc przeszukanie checkoutu nie udaje przeszukania commita; JSON rozpoznaje metoda EF Core zamiast własnej; `ReleaseModelLoadContext` bierze ścieżkę z `MigrationsLoadContext`, który ją teraz udostępnia (jednej właściwości w tym pliku plan nie wymieniał). Odrzucone: przeszukanie kilkoma procesami `git cat-file` naraz (dla typowego repozytorium zysk poniżej sekundy); jeden wspólny odczyt identyfikatorów dla `--baseline-ref` i wydania, bo zmieniłby wynik przy `submodule.recurse`; wspólna metoda ścieżki do zestawów w `BaselineRefTestBase`, bo wspólne pliki pomocnicze testów zmienia teraz tylko r2.
- Zgodność wstecz: CLI, kody wyjścia, konfiguracja, raporty i publiczne API bez zmian. `SAFE`: `GitBaseline` woła nowe klasy, a polecenia gita, komunikaty i wynik `--baseline-ref` zostają te same; paczki `Core` i `Tool` mają nowe typy wewnętrzne, `Core` udostępnia je zestawowi `MigrationGuard.Tool` i jego testom.
- 2026-12-22, `verify`: build Release 0 ostrzeżeń; 1554 testy zielone w 8 przebiegach, 0 pominiętych (`Tool.Tests`: 178 na .NET 8, 183 na .NET 10, 193 na .NET 11); cztery paczki; `dotnet format` bez uwag. Nowe testy padały na asercjach przed implementacją. `dotnet ef migrations has-pending-model-changes` nie widzi zmian w żadnym z trzech kontekstów na EF Core 8, 9, 10 i 11.
- 2026-12-22, wyjście narzędzia przed etapem i po nim: 132 uruchomienia na .NET 8, 10 i 11, w formatach `text` i `sarif`, z poprawnym, nieistniejącym i niedozwolonym `--baseline-ref`. Stdout, stderr i kody wyjścia identyczne (54 razy kod 0, 54 razy 1, 24 razy 2).
- 2026-12-22, scalenie z otwartymi PR: do brancha weszły `feat/release-0-7-0` (z e5b, e6, e7 i poprawką MC0001) i `feat/evidence-c3a`. Konflikty były w `MigrationGuard.sln` i w liście `InternalsVisibleTo` w `MigrationGuard.Core.csproj`; w obu zostały wpisy obu stron. Build bez ostrzeżeń, 2001 testów zielonych w 9 przebiegach, cztery paczki. PR trzeba scalić po tagu `v0.7.0`, żeby kod 0.9.0 nie wszedł do tamtego wydania.
- 2026-12-22, wszystkie otwarte PR razem, czyli powyższe i `feat/release-context-r2` (`2772ffc`), na lokalnym branchu: merge bez konfliktów, build bez ostrzeżeń, 2154 testy zielone w 9 przebiegach, 0 pominiętych, cztery paczki. Poprawki nie były potrzebne.
