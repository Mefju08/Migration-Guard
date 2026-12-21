# Run log — e4 (README, nota wydania, notatki, wersja)

- 2026-12-22: branch `feat/release-0-6-0-e4` od `feat/release-0-6-0-e3`, po zielonym `verify` i CI etapu e3 (704 testy w obu miejscach). Run logi e1–e3 są w tej gałęzi, a nie w gałęzi domyślnej, bo etapy są układane jeden na drugim.
- 2026-12-22: przykłady raportów w README pochodzą z uruchomienia CLI i `MigrationCheck.Assert` 0.6.0 na fixture'ach PostgreSQL (23 znaleziska w 17 z 24 migracji); w raporcie z testu skrócono tylko katalog checkoutu do `/src`. Przykłady własnej reguły i uruchomienia silnika zostały skompilowane i uruchomione na tych samych fixture'ach.
- 2026-12-22: decyzje w ramach planu, bez źródła wprost:
  - lokalizacje, pokrycie i migracje bez `Down` opisuje jedna sekcja README „Reading the report”, bo dotyczą i testu, i CLI;
  - nota wydania ma osobno zmiany, przez które build może zacząć padać, i zmiany, po których znalezisk jest mniej;
  - przykład weryfikacji pobiera paczkę przez `gh release download`, żeby nikt nie sprawdzał pliku z nuget.org.
- 2026-12-22: `code-review` (high): 6 uwag, wszystkie naprawione. Jedna była starsza: README twierdziło, że kod 2 nigdy nie daje SARIF, a przy nieprzeczytanej migracji plik powstaje. Nota miała migracje bez `Down` pod nagłówkiem o buildach, które zaczną padać, a pętla weryfikacji ukrywała błąd wcześniejszej paczki.
- 2026-12-22: `claims-checker` sprawdził 19 twierdzeń z noty i README: 17 potwierdzonych, dwa oznaczone jako wniosek potwierdzone osobno (porównanie API z tagiem `v0.5.0`; plik podpisu w paczce pobranej z nuget.org, nieobecny w paczce z CI). Zdanie o lokalizacji w nocie złagodzone, bo zapasem jest pierwsza linia `Up`.
- 2026-12-22: `security-review` nie dotyczy: etap zmienia dokumentację i numer wersji.
- 2026-12-22: `simplify`: „Files and lines” przeniesione za CLI i CI, drugi przykład raportu skrócony do tego, co nowe, ostrzeżenie o uruchamianiu kodu migracji przy opisie CLI, polecenia weryfikacji w README bez numeru wersji, notatki bez powtórzeń z ADR-005 i stron reguł. Pominięte: płytkie pobieranie gałęzi docelowej zamiast `fetch-depth: 0`, bo to starszy przykład spoza zmiany, a zamiennika nikt nie uruchomił.
- 2026-12-22: `verify`: build bez ostrzeżeń, 704 testy zielone, 0 pominiętych; kodu C# etap nie zmienia. Narzędzie zainstalowane z paczki 0.6.0 na fixture'ach: tekst i SARIF kończą się kodem 1, 23 znaleziska mają lokalizację w istniejącym pliku. Skrypt SBOM z wersją 0.6.0 oraz kroki wersji i noty wyjęte z `release.yml` przechodzą dla `v0.6.0`.
