# Run log — e6 (edycja SQL Server)

- 2026-12-22: branch `feat/evidence-e6` od `feat/evidence-e5b` po zielonym CI PR 19 (18 z 18 zadań).
- 2026-12-22, zrobione według planu: klucz `edition`, `DbProvider.SqlServer(2022, SqlServerEdition.Standard)`, tabela skutków edycji dla MC0003, MC0004, MC0005, MC0011 i MC0015. Laboratorium porównuje każdy plik z profilem jego edycji, więc z listy rozbieżności zniknęły wpisy e6. Został jeden rodzaj wpisu, „decyzja w c4” (klucz obcy wewnątrz `CREATE TABLE`).
- 2026-12-22, decyzje, których plan nie rozstrzygał:
  - wiedza o edycji jest w `SqlServerProfile`. Reguły pytają tylko profil: MC0003 dostaje od niego zdanie, dlaczego serwer odrzuci indeks online (`NonBlockingIndexFailure`);
  - MC0003 na `standard` zgłasza indeks online także na tabeli z tej samej migracji, bo błąd 1712 zatrzymuje migrację niezależnie od tego, czy ktoś używa tabeli (pomiar `mc0003-online-new-table`);
  - MC0011 na `standard` i przed wersją 2012 mówi „rewrites”, nie „may rewrite”: w pomiarze bez funkcji Enterprise każda taka kolumna przepisała tabelę. Bez edycji zostaje „may rewrite”;
  - literał binarny (`0x01`) jest na liście stałych, choć plan go nie wymienia. Pomiar kolumn `binary` i `varbinary` użył właśnie takich wartości i tabela nie została przepisana;
  - `"edition": ""` to błąd konfiguracji, tak jak każda nieznana wartość. `null` znaczy to samo co brak klucza;
  - rada dla `standard` nie wymienia operacji online ani EF Core 9, bo nie ma w niej osobnej transakcji.
- 2026-12-22, różnica między dokumentacją a pomiarem: strona `ALTER TABLE` wyłącza z szybkiego dodawania kolumnę, z którą maksymalny rozmiar wiersza przekracza 8060 bajtów. Na SQL Server 2022 Developer (jednorazowy kontener, 20 000 wierszy) `nvarchar(4000)` obok innych szerokich kolumn zmiennej długości nie przepisało tabeli (2,5 kB logu). Reguła tego warunku nie sprawdza, bo operacja nie pokazuje pozostałych kolumn; strona MC0011 o tym mówi.
- 2026-12-22, dodane na prośbę orkiestratora (problem opisany w dzienniku e5b): MC0010 nie zgłasza na SQL Server surowego SQL, który radzą MC0003, MC0004, MC0005 i MC0015. Zrobione w e6, a nie w osobnym PR, bo wyciszenie zależy od edycji i wersji: na `standard` te same polecenia kończą się błędem 1712, więc są dalej zgłaszane.
  - T-SQL nie wymaga średnika między poleceniami, więc wzorzec opisuje całe polecenie, a nie jego początek. Wszystko, czego wzorzec nie zna, jest zgłaszane;
  - wyciszone jest jedno polecenie online w operacji, poza transakcją albo bez wcześniejszej blokady w tej samej transakcji. Tak brzmi rada;
  - MC0003 nadal liczy te polecenia jak blokadę do `COMMIT`, gdy nie mają `suppressTransaction: true`;
  - `ALTER COLUMN` bez `NULL` i bez `NOT NULL` jest zgłaszane, bo kolumna zaczyna przyjmować NULL;
  - każda wyciszona postać ma pomiar. Doszło pięć przypadków: indeks z `UNIQUE`, z filtrem, z `NONCLUSTERED` i `INCLUDE`, surowy indeks w transakcji oraz zmiana typu kolumny dopuszczającej NULL. Test łączy je z regułą w obu edycjach.
- 2026-12-22, różnica w pomiarze wyjaśniona i naprawiona w metodzie: indeks `CREATE NONCLUSTERED INDEX … INCLUDE … WITH (ONLINE = ON)` wyszedł na wszystkich edycjach z funkcjami Enterprise jako blokujący. Laboratorium obserwowało pracę tylko poleceń pasujących do `CREATE [UNIQUE] INDEX`, więc ten jeden przypadek oceniło po blokadzie, którą operacja trzyma na końcu. Wzorzec zna teraz `NONCLUSTERED`, a test sprawdza, że każda zapisana operacja online na mierzonej tabeli jest obserwowana. Pomiar czterech wariantów Enterprise powtórzono.
- 2026-12-22, przegląd `code-review` na poziomie `high`: sześć drobnych uwag, wszystkie naprawione. Komentarz po poleceniu online nie powoduje już zgłoszenia MC0010, notka o wykrytym providerze mówi o edycji SQL Server, README wymienia klucz `edition`, a testy narzędzia sprawdzają kody wyjścia 1 i 2 dla edycji.
- 2026-12-22, bezpieczeństwo: osobnego `security-review` nie było. Zmiana czyta nowy klucz konfiguracji porównywany z dwiema wartościami i dopasowuje wzorce do tekstu SQL z migracji; nie buduje zapytań ani poleceń, nie dotyka sekretów ani uprawnień. Czas dopasowania tych samych wzorców (moduł `re` Pythona, teksty do 100 000 powtórzeń) rośnie w przybliżeniu liniowo.
- 2026-12-22, porządki (`simplify`): tekst SQL jest dzielony na polecenia raz na operację, a nie dwa razy; jedno zdanie o braku operacji online w Standard; test korzysta z tego samego profilu co laboratorium. Odrzucone:
  - zapamiętanie wyników klasyfikacji i podziału na transakcje, bo oszczędność to milisekundy;
  - trójstanowa „zdolność” zamiast pytań o edycję i jedna tabela rad z rozpoznawaniem, bo warunki różnią się między regułami (wersja 2012, 2016) i każdy tekst jest inny;
  - ogólne punkty rozszerzenia profilu dla opcji konfiguracji i notki wykrywania, bo korzystałby z nich jeden provider.
- 2026-12-22, `verify`: build Release 0 ostrzeżeń; 1616 testów zielonych w 8 przebiegach, 0 pominiętych, bez Dockera; cztery paczki. W pierwszym przebiegu test `UnusableSymbols_ChangeOnlyTheLocations` padł w `Dispose`, bo Windows trzymał plik w katalogu tymczasowym; asercje przeszły, a drugi pełny przebieg był zielony. `dotnet format` na Windows zgłasza tylko pięć miejsc w `Ops.cs`, bo chce CRLF wbrew `.gitattributes`, tak jak w e5a i e5b. Narzędzie uruchomione na migracjach SQL Server: `standard` i `enterprise` dają kod 1 i różne rady, `developer` daje kod 2.
- 2026-12-22, do osobnego PR przed e7, na prośbę orkiestratora: rada MC0001 dla wymaganej kolumny.

## Zgodność wstecz

| Powierzchnia | Dotąd → teraz | Ocena |
|---|---|---|
| Klucz `edition` w `migrationguard.json` | nieznany klucz był pomijany → `enterprise` albo `standard`; inna wartość, inny provider albo brak providera to błąd konfiguracji, kod 2 | RISKY: tylko dla kogoś, kto miał już taki klucz |
| `DbProvider.SqlServer(int)`, `new SqlServerProfile(int)` | jeden parametr → drugi, opcjonalny `SqlServerEdition?` | BREAKING binarnie: kod skompilowany z 0.6.0 trzeba skompilować ponownie; źródła bez zmian |
| Nowe `SqlServerEdition`, `SqlServerProfile.Edition`, `ProviderProfile.NonBlockingIndexFailure` | brak → dodane | SAFE |
| MC0010 na SQL Server | surowe polecenia z `ONLINE = ON`, które radzi narzędzie, były zgłaszane → milczy, gdy polecenie jest samo i działa online | SAFE: mniej zgłoszeń; linia `Coverage` liczy je jako przeanalizowane |
| MC0003, MC0004, MC0005, MC0011, MC0015 bez edycji | te same zgłoszenia i poziomy; zmieniony tekst rad | RISKY: tylko dla testów, które porównują treść |
| MC0003, MC0004, MC0005, MC0011, MC0015 z edycją | nowe zachowanie dostępne tylko po ustawieniu klucza; na `standard` indeks online to Error, więc kod wyjścia 1 | SAFE bez klucza |
