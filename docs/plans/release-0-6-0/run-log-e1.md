# Run log — e1 (indeksy, brak `Down`, pusty powód, pokrycie)

- 2026-12-21: branch `feat/release-0-6-0-e1` od `origin/master` (`f60cd53`). PR planu był już scalony, więc `master` zawiera cały branch planu i nie trzeba zaczynać od niego.
- 2026-12-21: punkt odniesienia: build Release bez ostrzeżeń na SDK 11.0.101.
- 2026-12-21: testy najpierw: 19 nowych przebiegów padło na asercjach przed implementacją. Testy strażnicze (adnotacja `false`, adnotacja innego providera, starszy albo nieznany Npgsql, inne wyjątki z `Up` i `Down`) przechodziły od początku, bo pilnują zachowania, które ma zostać.
- 2026-12-21: fixture'y wygenerowane `dotnet-ef` 10.0.2 (projekt EF 8) i 11.0.1 (projekt EF 11):
  - PostgreSQL: `CreateCustomerNameIndexConcurrently`, `DropOrderSummaryOneWay` (ręcznie usunięte `Down`), `DropOrderPayloadBlankReason` (ręcznie dodany atrybut);
  - SQL Server: `SqlCreateProductCodeIndexOnline`;
  - EF 11: `Ef11CreateWidgetIdNameIndexConcurrently`, `Ef11DropWidgetIdNameIndexConcurrently`. Npgsql 11.0.0 sam dodał adnotację do `DropIndex`, zgodnie z planem.
- 2026-12-21: decyzje w ramach planu, bez źródła wprost:
  - linia `Coverage:` stoi zaraz po wierszu z werdyktem (po `Summary:` albo po „no issues found”), przed notatkami, bo opisuje zakres tego werdyktu;
  - notatka o pustym powodzie powstaje raz na regułę i migrację, żeby powtórzony atrybut nie powtarzał notatki;
  - tekst pokrycia tworzy publiczne `DiagnosticFormatter.FormatCoverage`, bo CLI jest osobnym zestawem, a oba raporty i SARIF mają mieć jedno brzmienie;
  - liczba migracji fixture'ów w testach `--baseline-ref` jest jedną stałą, bo zmienia się z każdym etapem.
- 2026-12-21: code-review (high): 6 uwag, 5 drobnych poprawionych. Jedna dotyczy starszego kodu i jest poza planem: wyjątek MC0003 dla tabeli utworzonej w tej samej migracji porównuje nazwę bez schematu (`CreateIndexRule.cs`, zbiór `newTables`), więc `audit.Users` utworzone obok indeksu na istniejącym `public.Users` ucisza regułę.
- 2026-12-21: security-review nie dotyczy: diff nie zmienia uwierzytelniania, uprawnień, sekretów ani komend i zapytań budowanych z danych.
- 2026-12-21: simplify: połączone dwie pary testów z identycznym uruchomieniem, prostszy test loadera, `OfType` zamiast rzutowania w MC0010, wspólna metoda `Annotated` w pomocniku testów. Świadomie pominięte: pamięć podręczna wersji providera (koszt rzędu milisekund na przebieg według oszacowania, bez pomiaru), jednokrotne liczenie rozpoznanego SQL (wiąże silnik z regułą) i przeniesienie warunków z MC0003 i MC0018 do metod profilu (profil już dziś podaje regułom nazwy adnotacji, tak jak przy MC0014).
- 2026-12-21: verify (Release, pełny zakres): build bez ostrzeżeń, 583 testy przeszły, 0 padło, 0 pominięto (Core 295, Testing 87, EF 11 1, Tool 66 na net8.0, 66 na net10.0 i 68 na net11.0), format 48 plików bez uwag. Punkt odniesienia to 538 testów. Zbudowane CLI uruchomione na fixture'ach PostgreSQL, SQL Server i EF 11 kończy kodem 1 i pokazuje linię `Coverage:`.
