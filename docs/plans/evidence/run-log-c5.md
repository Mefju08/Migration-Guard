# Run log — c5 (README i wydanie 0.8.0)

- 2026-12-23: branch `feat/evidence-c5` od poprawionego `feat/evidence-c4` (`1480002`). Kolejność scalania: [PR 31](https://github.com/Mefju08/Migration-Guard/pull/31) (c4), potem ten etap.
- 2026-12-23: wydanie 0.7.0 jest opublikowane (`gh release list`: „Latest”), więc nota 0.8.0 obejmuje wszystko od tagu `v0.7.0`: raporty dla CI (r2, PR 23), wnętrze etapu r1 bez skutku dla użytkownika (PR 26), c3 (PR 27) i c4 (PR 31).

## Decyzje

- **Kolejność noty** (prośba sesji prowadzącej): najpierw sześć podniesień do Error i sposób ustawienia ich po swojemu, potem usunięte `ProviderProfile.IndexCreationSeverity`, dalej reszta. Do pierwszej części trafiło też zdanie o MC0005, bo reguła zna teraz typ z wcześniejszych migracji i z modelu, więc może zgłosić zmianę, której 0.7.0 nie widziało.
- **Ograniczenie ustawienia `severity`** jest w nocie wprost: poziom dotyczy wszystkich zgłoszeń reguły, więc `"MC0003": "warning"` obniża też indeks online, który na edycji Standard przerywa migrację.
- **Liczby z korpusu w README** są podane dla SQL Server Enterprise, bo obie edycje powtarzają te same zgłoszenia i ich suma liczyłaby je dwa razy. Obok stoją ograniczenia: projekty publiczne i wybrane celowo, oba odczyty modelu językowego, reguły poprawione na tych samych projektach, brak pomiaru tego, czego reguły nie widzą, i małe próbki. Bez porównań z innymi narzędziami.
- **Test liczb w README** (`The_readme_shows_the_numbers_of_the_report`): nowy przebieg korpusu zmienia raport, a README bez testu zostałoby ze starymi liczbami. Nota nie jest tym testem objęta, bo opisuje wydanie, które się nie zmienia.
- **Raport zachowuje dopisek**, że werdykty oceniał tylko model. Próbka 30 werdyktów (`docs/evidence/verdict-sample.md`) czeka na właściciela.
- README wymienia `--format github|azure|markdown` i `--report`, bo pierwszy raz wychodzą w tym wydaniu, a pełny opis zostaje w `docs/ci.md`. Większa przebudowa README należy do planu `release-context` (r7).
- Przykład zmiany poziomu w README ustawiał MC0009 na Warning, czyli na wartość domyślną. Teraz pokazuje MC0006, dla którego ma skutek.
- `docs/ci.md` mówiło „newer than version 0.6.0”. Wydanie 0.7.0 tych opcji nie ma, więc strona podaje 0.8.0.

## Sprawdzenia

- Cztery paczki 0.8.0 zbudowane lokalnie. Narzędzie zainstalowane z paczki, z osobną pamięcią podręczną NuGet, i uruchomione na fixture'ach: PostgreSQL, SQL Server z edycją `enterprise`, `standard` i błędną (kod 2), MySQL, Pomelo, Oracle i projekt web. Porównanie paczek 0.7.0 i 0.8.0 na tych samych fixture'ach pokazuje wszystkie sześć podniesień, a z ustawieniami z noty te zgłoszenia wracają do Warning. Scenariusz scalonej gałęzi z baseline kończy się kodem 0, a z nieczytelną migracją w baseline kodem 1 z MC0004.
- Jeden przebieg z `--format github` i trzema `--report` zapisał Markdown, SARIF i Azure; każde z 48 znalezisk w SARIF wskazuje istniejący plik.
- Program z paczką `MigrationGuard.Testing` 0.8.0: `Analyze`, `Severity`, `WriteBaseline`, baseline, własna reguła z README i `Assert` działają.
- 869 odnośników do plików i sekcji repo w dokumentacji poza planami prowadzi do istniejących miejsc, także te z `v0.8.0` w adresie.

## Przegląd

- `code-review` na poziomie high dał sześć uwag. Poprawione: opis MC0009 w nocie (surowy `UPDATE` nowej kolumny zostaje jako Warning), brakujące nowe zgłoszenia po linii `GO` na SQL Server, brakująca cisza MC0009 dla usuwanych widoków i indeksów, liczba projektów wpisana na stałe w teście oraz zdanie dziennika o sprawdzeniu poziomów, którego wtedy jeszcze nie było w całości. Bez zmiany: linia `--format text|sarif` w `docs/SPEC.md` opisuje fazę 4 pierwotnego planu, a nie obecne opcje.
- Osobne sprawdzenie 20 twierdzeń noty i README z kodem i raportem: 16 potwierdzonych, trzy sprzeczne (MC0006, MC0007 i MC0009 opisane za szeroko) i jedno niesprawdzalne we wskazanych plikach, bo dotyczy wersji 0.7.0. Opisy poprawione w nocie, a dla MC0007 także w `docs/rules/MC0007.md`. Usunięte `IndexCreationSeverity` potwierdza `git diff v0.7.0`.
- Przy okazji poprawione dwa nieaktualne komentarze o poziomach w `SqlServerProfile` i `MySqlProfile`.
