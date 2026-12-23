# Dziennik etapu r6: korpus

Branch `feat/release-context-r6` od `feat/release-context-r5`, z włączonym `feat/evidence-c5` (przygotowanie wydania 0.8.0).
Zastępuje PR 28, 29 i 30. Scalać po tagu `v0.8.0`, zwykłym merge commitem.

## Scalenie z 0.8.0

- Migracje, które wydanie ma, są historią kolumn tak samo jak te z baseline. Operacje i modele czyta jedno miejsce,
  `LoadedMigrations`, więc żadna metoda `Up` nie działa dwa razy i żaden model nie jest budowany dwa razy.
- Kolejność historii: z `--release-ref` najpierw migracje wydania, bo wydanie mówi dokładnie, co jest w bazie. Bez wydania
  zostaje kolejność z 0.8.0: najpierw pominięte.
- Migracja z historii ma też wersję EF Core. Bez niej podział na transakcje byłby inny niż w pełnym przebiegu.
- Test niezmiennika z `BaselineHistoryTests` działa także z `--release-ref`, na tych samych 9 kontekstach.

Czas CLI na 500 migracjach i 40 tabelach (mediana z 7 uruchomień):

| Przebieg | r5 | 0.8.0 | po scaleniu |
|---|---|---|---|
| wszystkie migracje | 0,31 s | 0,20 s | 0,34 s |
| `--baseline-ref` | 0,42 s | 0,30 s | 0,49 s |
| `--release-ref` | 0,61 s | - | 0,67 s |

## Decyzje

- **Wydaniem jest commit głównej linii sprzed commita, który dodał migrację.** Dzięki temu porównanie używa źródeł i migawki
  z tamtej chwili. Odrzucone: model poprzedniej migracji z dzisiejszymi źródłami, bo kod późniejszy niż usunięcie dawałby
  fałszywe „nie używa”.
- **Drugi pomiar: usunięcie o jedno wydanie później.** EF Core zapisuje usunięcie razem ze zmianą modelu, więc wydanie sprzed
  commita prawie zawsze jeszcze mapuje kolumnę i pierwszy pomiar mówi mało o Warning i o braku zgłoszenia. Drugi pokazuje, co
  zobaczy autor, który posłucha rady MC0001. Tego pomiaru nie było w planie.
- **MC0019 liczony także w dniu migracji**, z migawką tamtego commita. Dzisiejsza migawka ukrywa kolumnę, którą projekt
  usunął później.
- **Sandbox pobiera całą historię, a analiza ma limit 40 minut zamiast 10.** Powód jest w `corpus/README.md`; izolacja się nie
  zmienia.
- Kształt MC0019 ma skrót nazwy kolumny, więc każda kolumna dostaje osobny werdykt: o prawdziwości decyduje jej historia.
