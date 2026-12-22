# Run log: r2 (raporty CI)

- 2026-12-22: branch `feat/release-context-r2` od `origin/docs/release-context-plan` (`bf535e5`), bo plan nie jest jeszcze na `master`. Zakres: decyzja 4 planu bez `json` i `gitlab` (p2) oraz akcji (p4). Bez zmian w `docs/SPEC.md` (r3), README (r7), regułach i plikach etapu r1.
- 2026-12-22: sposób szukania poleceń sprawdzony w kodzie agentów: `ActionCommand.cs`, `ActionCommandManager.cs`, `OutputManager.cs` i `FileCommandManager.cs` w `actions/runner` oraz `Command.cs`, `CommandStringConvertor.cs` i `TaskCommandExtension.cs` w `azure-pipelines-agent`.

## Decyzje, których plan nie rozstrzygał

- 2026-12-22: `--report` przyjmuje te same formaty co `--format`, także `text`. Jedna lista jest prostsza niż dwie, a plik `text` ma pełną listę znalezisk, gdy podsumowanie zostało przycięte.
- 2026-12-22: tekst z zestawu, który agent wziąłby za polecenie, dostaje widoczny zapis `\u0023` albo `\u003A`, na stdout i na stderr. Niewidoczny znak zmieniłby nazwę bez śladu. W SARIF `#` jest zapisany jako `\u0023`, więc odczytany tekst się nie zmienia; dlatego zmienia się też `SarifReport.cs`, którego plan przy r2 nie wymienia.
- 2026-12-22: tekst jest zabezpieczany w tej postaci, w jakiej wyjdzie ze strumienia. Strona kodowa konsoli Windows (sprawdzone 437, 852 i 1252) zamienia znaki `＃`, `：` i `＜` na `#`, `:` i `<`, już po zakodowaniu poleceń. Pierwsza wersja wymuszała UTF-8 na przekierowanym wyjściu, ale test runnera korpusu wykazał, że program czytający wyjście kodowaniem konsoli dostaje wtedy zniekształcone litery, więc kodowanie wyjścia zostało bez zmian.
- 2026-12-22: nieodczytane migracje dają jedną adnotację `error` z liczbą i pierwszą przyczyną. Bez niej krok kończy się kodem 2, a w pull requeście nie widać dlaczego.
- 2026-12-22: znalezisko bez pliku w repozytorium ma adnotację bez miejsca, a ścieżka jest w treści. Azure nie ma typu dla Info, więc te znaleziska są tylko w logu i w podsumowaniu.
- 2026-12-22: limit podsumowania to 1 000 000 bajtów, żeby zmieściło się zdanie o przycięciu.
- 2026-12-22: stare pliki raportów znikają, zanim narzędzie uruchomi się ponownie z ASP.NET Core, bo drugi proces może w ogóle nie wystartować. Błędne `--report` niczego nie usuwa. Raport nie może zastąpić pliku z `--assembly` ani `--config`, a urządzeń z `/dev/` narzędzie nie usuwa.
- 2026-12-22: `--report` razem z `--write-baseline` to kod 2, bo tam nie ma analizy, z której powstałby raport.
- 2026-12-22: raport `markdown` nie podaje gotowego atrybutu `[SafeToRun]`, bo decyzja 7 planu i tak go usuwa.
- 2026-12-22: `docs/ci.md` używa polecenia `migration-check`, a nie `dotnet migration-check`. Sprawdzone na paczce z tego kodu: po `dotnet tool install --global` to drugie nie istnieje i kończy się kodem 1; działa tylko z manifestem lokalnym. README ma ten błąd w sześciu miejscach i czeka na decyzję (r7 zmienia README).

## Zostaje

- Ścieżka względna zapisana przez `PathMap`, której nie ma w repozytorium, trafia do adnotacji jako plik. Tak samo działa SARIF. Poprawka wymaga nowego pola przy lokalizacji w Core, a skutkiem jest tylko adnotacja bez podglądu kodu.
- W podsumowaniu Markdown GitHub sam robi odnośniki z tekstu, który wygląda jak jego zgłoszenie, commit albo użytkownik (`#1`, `@nazwa`), także po użyciu znaków ucieczki (sprawdzone w Markdown API). Prowadzą tylko do github.com. Usunąłby je znacznik `<code>` wokół całych opisów, co pogorszyłoby czytelność.

## Sprawdzenia

- 2026-12-22: 1469 testów zielonych, 4 paczki. Na lokalnym połączeniu z częścią c3a (PR nr 20) zielone są też wszystkie testy runnera korpusu (141).
- 2026-12-22: prawdziwy przebieg GitHub Actions na Linuksie i Windows: <https://github.com/Mefju08/Migration-Guard/actions/runs/51073521917>. Na obu adnotacje mają plik, linię i tytuł, a 15 błędów dało 9 adnotacji i dziesiątą „6 more findings”. Kolumny nazwane `::error::…`, `##[error]…` i ich odpowiedniki pełnej szerokości nie dodały żadnej adnotacji. Runner Windows ma stronę kodową 65001. Tymczasowy workflow usunięty po sprawdzeniu, bo adnotacje celowo złych migracji zaśmiecałyby każdy PR.
- 2026-12-22: stronę podsumowania w GitHub widać dopiero po zalogowaniu, więc obejrzana nie była. Plik podsumowania powstał w obu zadaniach, a ta sama treść w Markdown API GitHuba ma wszystkie sekcje i ani jednego odnośnika czy obrazka z nazw.
- Azure DevOps: tylko testy, które czytają polecenia tak jak kod agenta. Prawdziwego pipeline nie było.
