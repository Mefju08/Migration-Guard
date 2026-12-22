# Run log — c3a (część c3 niezależna od e7)

- 2026-12-22: branch `feat/evidence-c3a` od `origin/master` `695219a`. Etap c3 zależy od e7, którego jeszcze nie ma. Ta część przygotowuje runner i generator raportu, żeby po e7 zostały przebiegi, werdykty i sam raport. Poza zakresem: `src/`, `docs/rules/`, `docs/evidence/`, przebiegi dla edycji i werdykty.
- 2026-12-22: **runner, jego testy i `MigrationGuard.Corpus.WebFixture` są w `MigrationGuard.sln`**, w folderze `tools`. Zwykłe CI je buduje i testuje, bez Dockera i sieci. `dotnet pack` daje nadal cztery paczki.
- 2026-12-22: **runner sprawdza swoje znaleziska wydanym narzędziem.** Dotąd sam dokładał ASP.NET Core, gdy narzędzie nie umiało odczytać zestawu. Decyzje:
  - Dla każdego przebiegu runner uruchamia osobno `MigrationGuard.Tool.dll` i porównuje regułę, poziom, migrację, plik i linię każdego znaleziska oraz kod wyjścia. Różnica to błąd `analysis failed`, a projekt jest czerwony. Samo wywołanie kodu narzędzia w procesie runnera nie wystarcza, bo ponowne uruchomienie z ASP.NET Core jest w `Program.cs` narzędzia.
  - Proces runnera nadal jest potrzebny, bo SARIF nie mówi, której operacji dotyczy znalezisko ani jakie operacje ma migracja. Zawsze startuje z plikiem `MigrationGuard.Tool.aspnetcore.runtimeconfig.json` z paczki narzędzia. O tym, czy zestaw da się odczytać, decyduje tylko porównanie.
  - Pole `needsAspNetCore` znika z wyniku, a format ma wersję 2. Starszych wyników nowy runner nie czyta: są w artefaktach przebiegów i nikt inny ich nie używa.
- 2026-12-22: **edycja jest wymiarem przebiegu.** `RunConfiguration` ma listę edycji dla każdej bazy; pusta lista daje jeden przebieg bez edycji. Po e6 wystarczy dopisać `enterprise` i `standard` do listy dla `sqlserver`: dziś narzędzie odrzuca nieznany klucz `edition`. Wynik, werdykty i raport rozróżniają już edycje i nigdy ich nie sumują.
- 2026-12-22: **kształt operacji to jeden tekst**: rodzaj operacji i cechy zależne od reguły, w stałej kolejności. Decyzje:
  - Cechy liczy runner, a nie reguły. Reguła, która myli się co do operacji, nie może tego ukryć w kształcie. Drugi powód: klasy pomocnicze reguł w `MigrationGuard.Core` są wewnętrzne, a ta część nie zmienia `src/`.
  - Typ albo wyrażenie spoza listy znanych jest skrótem SHA-256. Kształty są więc różne, a wynik nie zawiera nazw ani SQL projektu.
  - Gdzie o prawdziwości rozstrzyga treść surowego SQL (MC0009, a MC0007 tylko wtedy, gdy SQL wymienia tabelę utworzoną w tej samej migracji), skrót treści daje osobny kształt i osobny werdykt.
  - Tabela, która przejęła nazwę usuniętej tabeli, ma stan `replaced`, a nie `new`, bo działająca aplikacja używa tej nazwy.
  - Cecha `message` to skrót komunikatu i rady bez nazw. Werdykt ocenia treść, więc po jej zmianie (także w c4) stary werdykt przestaje pasować, a raport nie powstanie bez nowego. Skrót rozdziela też przypadki, dla których reguła mówi co innego.
  - Porównanie cech z warunkami wszystkich reguł dodało: `transaction=none` w MC0007, wcześniejszy `CHECK (… IS NOT NULL)` w MC0004 (to rada dla PostgreSQL) i nazwy w skrócie MC0009, gdy migracja zmienia nazwy.
- 2026-12-22: **niezależne znaleziska.** W obrębie bazy i edycji liczą się różne trójki projekt, migracja, kształt. W sumie dla wszystkich baz ta sama zmiana (nazwa migracji bez daty i bez nazwy bazy na końcu) liczy się raz, z bazą, w której ma najwięcej znalezisk. Sprawdzone na wynikach przebiegu 51048098179: nazwy różnią się między bazami dla 5 z około 186 zmian bitwarden, 3 z 45 BLAZAM i żadnej z 24 Piranha. Takie zmiany są policzone osobno, więc liczba może być nieco zawyżona.
- 2026-12-22: **raport nie powstaje, gdy czegoś brakuje**: projektu bez analizy albo werdyktu. Lista brakujących kształtów z przykładami jest zarazem listą pracy dla c3. Testy używają sztucznych danych z liczbami policzonymi ręcznie. Podsumowanie `corpus.yml` pokazuje już liczbę niezależnych znalezisk i kształtów dla każdej reguły.
- 2026-12-22: **porównanie przebiegu [51048098179](https://github.com/Mefju08/Migration-Guard/actions/runs/51048098179) (po poprawkach narzędzia) z [51037478239](https://github.com/Mefju08/Migration-Guard/actions/runs/51037478239) (przed nimi)**, ustawienia domyślne: 1818 migracji zamiast 1804, nieodczytanych 0 zamiast 14, znalezisk 2835 zamiast 2838.

| Reguła | Przed | Po | Ubyło | Doszło |
|---|---|---|---|---|
| MC0002 | 277 | 278 | 0 | 1 |
| MC0005 (Error) | 112 | 101 | 11 | 0 |
| MC0007 | 277 | 288 | 0 | 11 |
| MC0009 | 115 | 99 | 16 | 0 |
| MC0010 | 423 | 435 | 0 | 12 |

  Pozostałe reguły bez zmian. Wszystkie 24 nowe znaleziska są w 14 migracjach, których wcześniej nie dało się odczytać. Każde sprawdzono w kodzie projektu na GitHubie i żadne nie wygląda na błędne: przy każdym MC0007 skrypt ma `UPDATE` na początku polecenia, MC0002 to zmiana nazwy kolumny `token` w OpenShock, a MC0010 zgłasza surowy SQL, który tam jest. Brakuje natomiast jednego MC0007: skrypt MySQL `2021-10-21_00_SetMaxAutoscaleSeatCount.sql` w bitwarden składa `UPDATE` z tekstu, a reguła czyta tylko początki poleceń. MC0010 zgłasza tę migrację jako nieprzeanalizowaną. To nie są werdykty.
- 2026-12-22: `code-review` (high): 8 uwag, wszystkie naprawione, z testami dla zmian widocznych w kształcie, werdyktach i raporcie. Najważniejsze: typ CLR dopuszczający `null` dawał kształt, który odrzucała kontrola wyniku; usunięcie indeksu nie liczyło się jako zmiana schematu, bo EF Core nie oznacza tej operacji jako operacji na tabeli. Ta sama przyczyna sprawiała, że tabela znana tylko z usunięcia indeksu nie trafiała na listę dużych tabel.
- 2026-12-22: `security-review`: bez podatności. Projekt może celowo podać fałszywy wynik także przy porównaniu z narzędziem, bo jego kod działa w obu procesach; porównanie wykrywa różnice niezamierzone. Mówi o tym `corpus/README.md` („it can be false”).
- 2026-12-22: `simplify`: jedno grupowanie według kształtu, jeden opis tego, które reguły liczą się przy dużych tabelach, jeden odczyt wyników w raporcie. Pominięte: nazwa pliku i argumenty uruchomienia z ASP.NET Core są też w `AspNetCoreRuntime` narzędzia, jako prywatne. Wspólna stała wymaga zmiany w `src/`, a rozjazd i tak wykryje porównanie z narzędziem.
