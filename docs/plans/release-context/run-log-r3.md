# Run log: r3 (werdykty MC0001 i MC0002 na tle wydania)

- 2026-12-23: branch `feat/release-context-r3` od `origin/master` (`2529e63`), gdzie są już r1 i r2.
- **PR scalać dopiero po tagu `v0.8.0`.** Plan kazał czekać ze startem na opublikowane 0.8.0; etap ruszył wcześniej, żeby nie wstrzymywać dalszych. Zmiana zachowania MC0001 i MC0002 należy do 0.9.0 i nie może wejść do wydania bez noty.

## Decyzje, których plan nie rozstrzygał

- 2026-12-23, **limit dwóch minut na proces gita.** Gdy przekroczy go przeszukanie źródeł, operacje, które od niego zależą, zostają Error, a nota podaje przyczynę; kodu 2 nie ma. Werdykty z samych modeli („wydanie nadal mapuje”, „żaden model nie mapował”) zostają. Powód: kod 2 odebrałby opcję właśnie dużym repozytoriom, a wynik i tak nie jest gorszy niż bez opcji. Warning też odpada, bo przepuściłby usunięcie, którego nikt nie sprawdził. Pozostałe polecenia gita (ref, lista plików, `git grep`) i brak treści w częściowym klonie to nadal kod 2, jak w ADR-004: bez nich nie wiadomo nawet, które migracje są wydane.
- 2026-12-23, **ścieżki z wydania w raportach.** Ścieżka jest częścią opisu znaleziska, więc przechodzi przez te same zabezpieczenia co nazwy z zestawu: `LogWriter` na wyjściu tekstowym i na stderr, kodowanie poleceń GitHuba i Azure, `MarkdownReport.Text`, SARIF z `#` jako `\u0023`. Osobnej drogi nie ma. Pilnuje tego test na commicie ze ścieżką, która ma nową linię, `::error::`, `##[`, `##vso[` i `<img>`, w pięciu formatach.
- 2026-12-23, **bez `--release-ref` treść i rada MC0001 i MC0002 zostają bez zmian co do znaku.** Plan mówił, że rada wskaże `--release-ref`. Werdykty korpusu (etap c3 planu `evidence`) są przypisane do kształtu znaleziska, który zawiera skrót treści i rady, więc nowe zdanie unieważniłoby wykonaną ocenę. Opcję podaje jedna nota raportu CLI, gdy są znaleziska tych reguł. To także lepsze miejsce: paczka testowa nie ma jeszcze takiej opcji.
- 2026-12-23, operacja bez znaleziska jest w `AnalysisResult.Release.Unused` jako `Diagnostic` z poziomem `None`, a nie w osobnym typie. Ma miejsce w kodzie i trafi do raportu JSON z p2 bez nowego kształtu. `Diagnostic.Release` jest właściwością `init`, a nie parametrem konstruktora, więc istniejące wywołania się kompilują.
- 2026-12-23, `Unconfirmed` obniża poziom w silniku, a nie w regule, bo tylko silnik zna nadpisania z konfiguracji. `info` i `none` działają, `error` nie podnosi.
- 2026-12-23, przy werdykcie `StillMapped` rada mówi dodatkowo, co zrobić, gdy kolumny używa już tylko model. Pełną nową radę wprowadza r5.
- 2026-12-23, surowy SQL sprawdzany jest pod nazwami z bazy, a źródła także pod nazwami właściwości i encji. Encja `Order` jest w SQL słowem kluczowym (`ORDER BY`), więc każdy widok dawałby Warning, a SQL i tak nie zna nazw encji.
- 2026-12-23, obiekt dodany po wydaniu ma tylko nazwy z bazy: wydanie nie może znać właściwości, która powstała później.
- 2026-12-23, gdy operacja pasuje tylko mniej więcej (brak schematu po jednej stronie, inna wielkość liter), liczą się obie nazwy: sprzed zmiany nazwy i niezmieniona. Pewne dopasowanie zostawia jedną.
- 2026-12-23, historia wydanych modeli czytana jest wstecz do pierwszego, który mapował obiekt, z cofaniem wydanych zmian nazw. Zatrzymuje się na operacji, która obiekt utworzyła, więc wcześniejsza kolumna o tej samej nazwie nie udaje dzisiejszej.
- 2026-12-23, trzy przypadki, w których porównanie dałoby fałszywe „bezpiecznie”, znalezione w przeglądzie i odtworzone testami:
  - Wydana migracja zmieniona po wydaniu. Jej SQL czytany jest z zestawu, więc widok usunięty z pliku znikał z oczu narzędzia, choć jest w bazie. Teraz `git diff` z checkoutem wskazuje zmienione pliki i są one przeszukiwane jak źródła. Plik tylko przeniesiony się nie liczy.
  - Nieznany dostawca bazy. Migracja może mieć SQL tylko dla jednego dostawcy, a bez dostawcy ten SQL nie powstaje. Nie ma wtedy porównania; nota mówi dlaczego.
  - Własny typ operacji (np. `CreateView` z dokumentacji EF Core). Nikt poza projektem nie wie, co wykonuje, więc daje Warning.
- 2026-12-23, które migracje czytać, a które pomijać, rozstrzyga `LoadedMigrations` w Core, a nie CLI, bo r4 potrzebuje tej samej reguły, a jego lista plików nie obejmuje `Tool`.
- 2026-12-23, git działa bez hooków i bez monitora plików (`core.hooksPath=/dev/null`, `core.fsmonitor=false`). `git diff` może odświeżyć indeks i uruchomić hook, a niektóre zespoły trzymają hooki w repozytorium, czyli także w cudzym PR.
- 2026-12-23, nota o wydaniu mówi „release … has N of the migrations” bez nazwy opcji, bo r4 użyje jej w paczce testowej.
- 2026-12-23, `docs/ci.md` i README bez zmian: zmienia je r7. Zdanie ADR-004 o paczce testowej zostaje prawdziwe do r4, a ADR-007 zapowiada zmianę.

## Fixture'y

- 2026-12-23: `ParallelContext` dostał dwie migracje, wygenerowane `dotnet ef` każdej wersji (8.0.34, 9.0.23, 10.0.16, 11.0.1): `DropPhone` (usunięcie kolumny z drugiej gałęzi) i `DropImports`, pusta, z ręcznie wpisanym `DropTable` tabeli, której nie miał żaden model. Bez nich scalonych gałęzi i wiersza „nigdy nie mapowany” nie dało się sprawdzić przez CLI.
- 2026-12-23: wydanie w testach to commit z migracjami do podanej włącznie i ze snapshotem utworzonym z pliku `Designer` tej migracji, bo EF Core generuje jedno i drugie tak samo (różnice tylko w nagłówku).

## Pomiar

- 2026-12-23: historia 500 migracji, 40 tabel, 29 MB plików, 499 wydanych, dwie operacje: kolumna usunięta z modelu 200 migracji wcześniej i tabela, której nie miał żaden model. Trzy przebiegi: 2,2–2,3 s wobec 0,6–0,7 s z samym `--baseline-ref`.
- Pierwsza wersja potrzebowała 27–30 s, bo budowała wszystkie starsze modele (ok. 60 ms każdy). Teraz model powstaje tylko wtedy, gdy jego plik `Designer` ma tę nazwę na końcu literału, a dla nazw z `_` także wtedy, gdy ma jej początek i koniec (`Address_Street`). Najgorszy przypadek zostaje: pospolita nazwa usunięta z modelu dawno temu, bo ma ją wiele innych tabel.
- Powtórka na końcowym kodzie, przy mniej obciążonej maszynie: 1,3 s, te same werdykty.

## Przegląd

- 2026-12-23, `code-review` (poziom high): 8 uwag, wszystkie poprawione. Trzy ważne to przypadki fałszywego „bezpiecznie” opisane w decyzjach; ich testy padały na asercjach przed poprawką. Jedna starsza: dwa czekania na proces gita miały osobne limity, więc razem mogły trwać dwa razy dłużej.
- 2026-12-23, `security-review` (argumenty gita, treść z wydania w raportach): bez podatności. Z dwóch drobnych uwag poprawiona jedna, hooki przy `git diff`, z testem, który padał przed zmianą. Druga zostaje: ścieżka w kształcie `[tekst](cel)` może w `message.text` SARIF wyglądać jak link. Było tak już wcześniej, a adresu z `//` w ścieżce nie da się zapisać.
- 2026-12-23, porządki (`simplify`): jedno przeszukanie checkoutu zamiast dwóch, historia modeli czytana raz na obiekt, ściślejszy filtr modeli dla nazw typu `legacy_id`, wspólne uruchamianie narzędzia w testach. Odrzucone:
  - usunięcie `SourceSearchTimeout`, bo test limitu przestałby sprawdzać kod wyjścia;
  - pominięcie porównania, gdy żadna migracja nic nie usuwa ani nie zmienia nazwy. Recenzent szacuje zysk na 3–5 s przy 50 000 plików, ale znikłaby nota o niepewnym wydaniu, a wtedy wydana migracja bez czytelnego identyfikatora jest po cichu analizowana jako nowa;
  - osobny odczyt samych operacji `Up` wydanych migracji, bo zysku nie zmierzono, a byłaby to druga droga odczytu.

## Sprawdzenia

- 2026-12-23, celowe usterki: wyłączone porównanie snapshotu daje czerwony `MergedBranches_AreNotComparedAndTheNoteSaysWhy`, a wyłączone przeszukanie źródeł czerwony `SourcesOfTheReleaseMentionTheColumn_IsAWarningThatNoSettingRaises` (oba na EF Core 8 i 9). Kod przywrócony.
- 2026-12-23, `verify`: build Release bez ostrzeżeń; 2355 testów zielonych w 9 przebiegach, 0 pominiętych (`Tool.Tests`: 279 na .NET 8, 292 na .NET 10, 310 na .NET 11); cztery paczki. `dotnet format` na Windows zgłasza cztery miejsca wyłącznie z powodu końca linii (repozytorium ma LF); z CRLF nie ma uwag.
- 2026-12-23, wyjście narzędzia przed etapem i po nim, bez `--release-ref`: 75 par uruchomień (pięć kontekstów, pięć formatów, bez `--baseline-ref`, z poprawnym i z nieistniejącym). Kody wyjścia identyczne; jedyna różnica to nota o `--release-ref`, w 25 parach ze znaleziskami.
- 2026-12-23, `dotnet ef migrations has-pending-model-changes`: bez zmian w trzech kontekstach na EF Core 8, 9, 10 i 11.
- Niesprawdzone: repozytorium, którego przeszukanie naprawdę trwa ponad dwie minuty (test ustawia limit zero); prawdziwe projekty (robi to r6); zmierzony koszt przy 50 000 plików.

## Zgodność wstecz

- `SAFE`: `--release-ref` jest nową opcją; bez niej znaleziska, poziomy, rady i kody wyjścia zostają te same. Nowe publiczne `Diagnostic.Release`, `AnalysisResult.Release`, `ReleaseVerdict` i `ReleaseComparison`; konstruktory bez zmian.
- `RISKY`: raport ze znaleziskiem MC0001 albo MC0002 ma jedną notę więcej, także w SARIF. Porównywanie całego tekstu raportu to zauważy; wynik i kod wyjścia nie.
- `SAFE`: `--baseline-ref` uruchamia gita bez hooków i monitora plików; wynik ten sam.
