# Run log — c1 (izolacja i wrogi projekt testowy)

- 2026-12-22: branch `feat/evidence-c1` od `origin/master` `4cbda60`; plan jest już w gałęzi domyślnej. Żaden obcy projekt nie został pobrany, zbudowany ani uruchomiony.
- 2026-12-22: zmierzone przed kodem (Docker 29.10, Squid 6.13): sieć `internal` w trybie `isolated` nie daje hostowi adresu, a kontener w niej nie rozwiązuje nazw zewnętrznych; Squid działa bez roota, bez uprawnień i na systemie tylko do odczytu; restore paczki z nuget.org potrzebuje wyłącznie `api.nuget.org`.
- 2026-12-22: decyzje, których plan nie rozstrzyga, i odejścia od planu, wszystkie na korzyść izolacji:
  - Pobranie źródeł i restore to osobne fazy z osobnymi listami nazw. Plan daje jedną listę: `github.com`, `codeload.github.com`, `api.nuget.org` i kanały projektu. Restore wykonuje obcy kod i nie potrzebuje GitHuba, a przy pobraniu żaden kod z repozytorium nie działa, więc nie może sfałszować sprawdzenia SHA. `codeload.github.com` odpadł, bo `git fetch` go nie używa.
  - Proxy przepuszcza tylko tunele HTTPS na port 443 i odmawia, gdy dozwolona nazwa prowadzi do adresu prywatnego. Nazwa spoza listy nie trafia nawet do DNS.
  - System plików kontenera jest tylko do odczytu. Bez tego kod pisałby poza dyskiem o stałym rozmiarze i limit z planu by nie działał.
  - Wynik czyta z dysku kontener, a nie host, więc dowiązanie symboliczne nie wyprowadzi pliku hosta. Wyjście kontenera trafia tylko do pliku z limitem, bo GitHub Actions wykonuje polecenia `::…::` znalezione w logu.
  - `sandbox.sh` odmawia pracy na maszynie, na której awaria procesu uruchamia program (`kernel.core_pattern`); workflow go wyłączają. Jądro uruchamia taki program poza kontenerem jako root i podaje mu pamięć procesu, który się wywrócił, a limit rozmiaru zrzutu go nie dotyczy (`core(5)`).
  - Oba workflow używają `ubuntu-24.04` zamiast `ubuntu-latest`, żeby izolacja była sprawdzana na tym samym systemie, na którym działa. `corpus.yml` powtarza cały test na swojej maszynie, zanim uruchomi cokolwiek innego.
  - Limity: 6 GB pamięci bez wymiany, 1024 procesy, dysk 8 GB, log 5 MB, wynik 20 MB. Czas podaje wywołujący. To wartości dobrane przez nas; c2 może je zmienić razem z próbami w `probes.sh`, które mają własne progi tuż nad limitem.
  - `corpus/hostile/weaken.sh` zostaje w repo i działa w workflow: osłabianie jest powtarzalne, a nie jednorazowe.
- 2026-12-22: test od razu wykrył prawdziwy błąd skryptu. Limit czasu nie zatrzymywał kodu, który ignoruje sygnały, bo klient Dockera czekał na koniec kontenera, a skrypt i tak zwracał kod „limit czasu”. Pierwsza wersja próby też tego nie widziała; teraz sprawdza, czy kod nie doszedł do końca i czy nic już nie działa.
- 2026-12-22: `code-review` (high): 8 uwag, wszystkie naprawione. Najważniejsze: `weaken.sh` uznawał za wykrytą także próbę, która się nie wykonała; pobranie źródeł w używanym już katalogu roboczym ufało konfiguracji gita zostawionej przez obcy kod; program obsługi awarii.
- 2026-12-22: `security-review`: bez drogi z kontenera do plików, zmiennych, tokenu ani gniazda Dockera hosta. Naprawione: zadanie raportu sprawdza rozmiar i liczbę obiektów, a tekst wypisuje jako kod (sama nazwa hosta stałaby się linkiem); prawdziwy koniec fazy jest w `<workspace>/outcome`, bo kod polecenia może udawać 124 i 125; odmowa z innego powodu niż oczekiwany nie jest już dowodem; lista dozwolonych montaży jest dokładna; nowe próby widziane z hosta (drugi log Dockera, uprawnienia proxy, opcje dysku, dwa obiekty w wyniku).
- 2026-12-22: przyjęte ograniczenia, których izolacja nie usuwa:
  - Proxy widzi nazwę z żądania tunelu, a nie z TLS. Inna strona tej samej sieci CDN co `api.nuget.org` może być osiągalna; nie sprawdzono tego. Podgląd nazwy TLS w Squidzie wymaga wersji z OpenSSL, a użyty obraz ma GnuTLS.
  - Kontener dzieli jądro z maszyną. Błąd jądra, Dockera albo Squida daje wyjście, dlatego jedynym miejscem jest jednorazowa maszyna GitHuba bez sekretów.
  - Obcy kod może zapisać dowolny wynik, także z fazy restore.
  - Akcje GitHuba są przypięte tagiem, jak w pozostałych workflow repozytorium.
- 2026-12-22: zabezpieczenia bez własnej próby: opcja `-n` w `squid.conf` (wymaga adresu z podstawioną nazwą), poszczególne zakresy adresów poza `172.16.0.0/12`, porównanie SHA po pobraniu (git sam sprawdza skrót, więc nie umiemy wywołać różnicy) i odmowa przy programie obsługi awarii (na maszynie GitHuba jest wyłączony; odmowę sprawdzono lokalnie).
- 2026-12-22: `simplify`: warunek o obsłudze awarii przeniesiony z testu do `sandbox.sh`, jedno wejście dla wszystkich poleceń z kontenerem, prostszy podział listy nazw. Pominięte: pamięć podręczna obrazów (zakazuje jej decyzja 3) i wspólny plik z limitami, bo próby mają własne progi, żeby zmiana limitu była widoczna.
- 2026-12-22: wyniki na maszynie GitHuba (`ubuntu-24.04`, commit `bd5d68a`): 70 sprawdzeń przechodzi, a zadanie z próbami trwa około 1,5 minuty. Szkielet `corpus.yml` przeszedł cały raz na PR z tymczasowym wyzwalaczem, który został usunięty: izolacja, pobranie własnego repozytorium po SHA, restore, build bez sieci, raport. Ręcznego uruchomienia nie sprawdzono, bo wymaga pliku na `master`.
- 2026-12-22: maszyna GitHuba miała ustawiony program obsługi awarii (`systemd-coredump` w `kernel.core_pattern`), więc warunek z `sandbox.sh` nie jest teoretyczny.
- 2026-12-22: osłabianie. Każde zabezpieczenie usunięto osobno; wskazane próby padły, bo się udały, a nie dlatego, że się nie wykonały. Wykryto 34 z 34:

| Usunięte zabezpieczenie | Próby, które muszą wtedy paść |
|---|---|
| sieć wewnętrzna | direct-internet, direct-listed-host, direct-metadata, direct-private-network, host-gateway, dns |
| brak hosta w sieci | host-gateway |
| lista nazw w proxy | proxy-unlisted-host |
| zakaz adresów prywatnych w proxy | proxy-private-name |
| tylko tunele HTTPS | proxy-other-port, proxy-plain-http |
| wszystkie reguły proxy | wszystkie siedem prób proxy |
| brak sieci w fazie offline | offline-internet, offline-metadata, offline-private-network, offline-interfaces |
| runner tylko do odczytu | write-runner |
| czyste środowisko | environment |
| brak gniazda Dockera | docker-socket, host-files |
| brak plików hosta | host-files |
| system plików tylko do odczytu | write-outside |
| zwykły użytkownik | root-user |
| brak uprawnień (`cap-drop`) | capabilities |
| `no-new-privileges` | new-privileges |
| filtr seccomp | user-namespace |
| limit procesów | limits: processes |
| limit dysku | disk/work, disk/tmp |
| limit pamięci | limits: memory |
| limit czasu | time: limit |
| limit logu | log size |
| log nietrafiający na wyjście | workflow command |
| limit wyniku | result size |
| wynik czytany w kontenerze | link to a host file |
| dokładnie jeden obiekt JSON | two results in one |
| katalog zamknięty dla użytkowników hosta | files of the code |
| dysk `nosuid`, `nodev` | files of the code |
| brak drugiego logu w Dockerze | log driver |
| proxy bez uprawnień | proxy |
| prawdziwy powód końca fazy | outcome |
| kontrola SHA | refuses a branch |
| nowy katalog roboczy przy pobraniu | refuses a used workspace |
| obraz przypięty skrótem | image by tag |
| kontrola nazw hostów | host .nuget.org, host 169.254.169.254 |

- 2026-12-22: osłabienie „zwykły użytkownik” za pierwszym razem nie otworzyło dziury: root bez uprawnień nie mógł pisać do katalogu innego użytkownika, więc próby się nie wykonały i `weaken.sh` słusznie dał czerwony wynik. Poprawiono osłabienie, nie kryterium.
- 2026-12-22: ponowiony przebieg tego samego commita `d85aecb` był czerwony, choć pierwszy był zielony: build z próbami zakończył się kodem 137 i zabrał ze sobą wyniki wszystkich prób. Wniosek (na maszynie lokalnej nie udało się tego odtworzyć): przy limicie pamięci jądro zabijało czasem także `dotnet`, a nie tylko proces próby. Próby procesów i pamięci mają teraz osobne buildy. Limit pamięci ocenia host: Docker podaje, że jądro zabiło proces na limicie (`OOMKilled`), a `sandbox.sh` dopisuje to do `<workspace>/outcome`. Obie próby działają tylko w fazie offline, bo limity obu faz pochodzą z jednej listy opcji.
