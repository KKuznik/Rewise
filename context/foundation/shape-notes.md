---
project: "Rewise"
context_type: greenfield
created: 2026-09-17
updated: 2026-09-17
product_type: web-app
target_scale:
  users: small
  qps: low
  data_volume: small
timeline_budget:
  mvp_weeks: 3
  hard_deadline: null
  after_hours_only: true
checkpoint:
  current_phase: 8
  phases_completed: [1, 2, 3, 4, 5, 6, 7]
  frs_drafted: 11
  gray_areas_resolved:
    - topic: "MVP scope — grupy"
      decision: "»grupa« = pytania z wielu artykułów naraz, nie nazwane zbiory; zarządzanie grupami poza MVP"
    - topic: "MVP scope — administrator"
      decision: "rola administratora wypada z v1; model płaski, zarządzanie kontami w kolejnej wersji"
    - topic: "źródło pytań w sesji"
      decision: "jeden przycisk; pytania z całej biblioteki użytkownika, bez ekranu wyboru"
    - topic: "format pytania i ocena odpowiedzi"
      decision: "jednokrotny wybór; poprawność rozstrzyga aplikacja, bez oceny odpowiedzi otwartych"
    - topic: "długość sesji"
      decision: "stała liczba pytań ustalona w produkcie, bez ekranu wyboru"
    - topic: "usuwanie artykułu"
      decision: "zamiast trwałego usuwania — wyłączenie artykułu z losowania; historia odpowiedzi zachowana"
    - topic: "czystość sygnału do reguły doboru"
      decision: "odpowiedzi z testu bezpośrednio po dodaniu artykułu nie zasilają doboru pytań"
    - topic: "definicja słabego pytania"
      decision: "odsetek odpowiedzi błędnych w całej historii pytania"
    - topic: "czynnik czasu w doborze"
      decision: "tak — im dawniej pytanie było zadane, tym większa szansa na powrót"
    - topic: "proporcja sesji"
      decision: "stała proporcja miejsc dla pytań słabszych i opanowanych, ustalona w produkcie"
    - topic: "pytania opanowane"
      decision: "wracają rzadziej, ale nigdy nie znikają z puli"
    - topic: "access model"
      decision: "konta z logowaniem, otwarta rejestracja, dane izolowane per konto"
    - topic: "roles"
      decision: "użytkownik + administrator; administrator zarządza kontami (podgląd, blokada, usunięcie konta z danymi)"
    - topic: "pain category"
      decision: "wiedza uwięziona w zakładkach + brak mechanizmu powtórek + koszt ręcznego tworzenia pytań"
    - topic: "cost moment"
      decision: "przy konkretnym problemie w pracy oraz przy powrocie do wcześniej poznanego tematu"
    - topic: "insight / why not an existing tool"
      decision: "świadoma decyzja o własnym narzędziu; budowa jest częścią nauki"
    - topic: "primary persona scope"
      decision: "jeden nazwany użytkownik — autor projektu"
  quality_check_status: accepted
---

# Shape notes — Rewise

Seed idea (verbatim, from the user):

> Narzędzie do utrwalania wiedzy dla jednego użytkownika. Ręczne wklejanie artykułów, generowanie pytań sprawdzających do artykułu, grupowanie artykułów tematycznie oraz okresowa sesja sprawdzająca z zestawem pytań z wybranej grupy. Do rozstrzygnięcia w planowaniu: reguła doboru pytań do sesji okresowej (sugestia: priorytet dla pytań słabo opanowanych i dawno niesprawdzanych) oraz zakres historii wyników. Otwarte: czy wdrożenie pod publicznym URL wchodzi w zakres MVP.

## Vision & Problem Statement

Wartościowe artykuły trafiają do zakładek i tam zostają. Po kilku tygodniach zostaje świadomość, że „coś o tym czytałem", bez dostępu do treści. Koszt ujawnia się w dwóch momentach: przy konkretnym problemie w pracy, gdy szukanie zaczyna się od zera mimo wcześniejszej lektury, oraz przy powrocie do tematu, który był już raz przerobiony. Składają się na to trzy rzeczy naraz — materiał jest zebrany w formie nieużywalnej, nic nie wraca do czytelnika po czasie, a ręczne przygotowanie materiału do powtórek kosztuje więcej, niż autor jest skłonny zapłacić.

Insight: gotowe narzędzia (Anki i podobne) zostały świadomie pominięte — autor chce narzędzia dopasowanego do własnego trybu czytania i traktuje budowę jako część nauki. Konsekwencja tej decyzji jest wpisana w projekt: wartość mierzy się realnym użyciem przez autora, nie porównaniem funkcji z istniejącymi narzędziami.

## User & Persona

Jeden użytkownik podstawowy: autor projektu. Osoba czytająca regularnie teksty techniczne, która chce, żeby powrót do przeczytanego materiału był wymuszony przez narzędzie, a nie przez własną dyscyplinę. Sięga po produkt w dwóch momentach: bezpośrednio po przeczytaniu artykułu (chce go „utrwalić", zanim zniknie) oraz co jakiś czas, gdy chce sprawdzić, ile z danego obszaru faktycznie pamięta.

Brak persony drugoplanowej w sensie produktowym — treść nie jest współdzielona. Istnieje natomiast druga rola operacyjna (administrator), opisana w sekcji kontroli dostępu.

## Access Control

Dostęp przez konto z logowaniem. Rejestracja jest otwarta — każda osoba może założyć konto i dostaje własną, odizolowaną przestrzeń. Żadne konto nie widzi artykułów, pytań ani wyników innego konta.

Model ról w MVP jest płaski — jedna rola:

- **Użytkownik** — pełne operacje wyłącznie na własnych treściach: artykuły, wygenerowane pytania, sesje sprawdzające i ich wyniki.

Osoba niezalogowana nie ma dostępu do żadnej treści poza ekranem logowania i rejestracji.

Rola **administratora** (podgląd listy kont, blokada konta, usunięcie konta wraz z danymi) była rozważana i została świadomie przesunięta poza pierwszą wersję w fazie 3 — dokładała osobne widoki i osobne ścieżki uprawnień przed dostarczeniem jakiejkolwiek wartości. Decyzja do rewizji po MVP.

## Success Criteria

Najmniejszy pełny przepływ, który dowodzi działania produktu:

```
1. użytkownik zakłada konto
2. użytkownik loguje się
3. użytkownik wkleja tekst artykułu → powstają pytania wraz z odpowiedziami
4. użytkownik przechodzi test do tego artykułu
5. użytkownik uruchamia jednym przyciskiem test przekrojowy z całej biblioteki
6. pytania znane słabiej pojawiają się częściej, znane dobrze — rzadziej
7. użytkownik widzi wynik sesji: ile odpowiedzi poprawnych, ile błędnych
```

### Primary
- Autor wraca do sesji sprawdzających regularnie przez miesiąc od uruchomienia, a odsetek błędnych odpowiedzi na pytania powtarzane maleje między kolejnymi wystąpieniami tego samego pytania.

### Secondary
- Dodanie artykułu jest na tyle szybkie, że staje się odruchem — od wklejenia tekstu do gotowego zestawu pytań mija na tyle mało czasu, że autor nie odkłada tej czynności na później.

### Guardrails
- Żadne konto nie widzi artykułów, pytań ani wyników innego konta. Przy otwartej rejestracji to warunek, nie życzenie.
- Raz zapisany artykuł i jego pytania pozostają dostępne; nieudane generowanie nie kasuje treści, która już istniała.

## User Stories

### US-01: Użytkownik utrwala wiedzę z nowo przeczytanego artykułu

- **Given** zalogowany użytkownik, który właśnie przeczytał artykuł
- **When** wkleja jego treść i zatwierdza dodanie
- **Then** dostaje zestaw pytań jednokrotnego wyboru wygenerowanych z tego tekstu i może od razu przejść test sprawdzający

#### Acceptance Criteria
- Pytania odnoszą się do treści wklejonego tekstu, nie do wiedzy ogólnej z dziedziny.
- Nieudane generowanie nie kasuje zapisanej treści artykułu — użytkownik nie traci tego, co już wkleił.
- Odpowiedzi z testu wykonanego bezpośrednio po dodaniu artykułu nie zasilają doboru pytań w kolejnych sesjach (mierzą pamięć krótkotrwałą).

## Functional Requirements

### Konto i dostęp
- FR-001: Użytkownik może założyć konto. Priority: must-have
  > Socrates: Rozważony kontrargument: „otwarta rejestracja zaprasza obcych — każde nowe konto to koszt generowania pytań na rachunku autora". Rozstrzygnięcie: wymaganie zostaje bez zmian; ryzyko przyjęte świadomie, ograniczanie rejestracji odłożone.
- FR-002: Użytkownik może zalogować się i wylogować. Priority: must-have
  > Socrates: Rozważony kontrargument: „wylogowanie to martwy przycisk na własnym urządzeniu". Rozstrzygnięcie: zostaje jak jest.
- FR-003: Użytkownik widzi wyłącznie własne artykuły, pytania i wyniki. Priority: must-have
  > Socrates: Rozważony kontrargument: „to bariera, nie zdolność użytkownika — ta sama decyzja żyje w dwóch miejscach dokumentu". Rozstrzygnięcie: świadome powielenie; wymaganie zostaje, bariera również.

### Biblioteka
- FR-004: Użytkownik może dodać artykuł przez wklejenie jego treści. Priority: must-have
  > Socrates: Rozważony kontrargument: „ręczne wklejanie to tarcie dokładnie w momencie, gdy łatwiej kliknąć zakładkę — bez wklejenia adresu biblioteka może nie urosnąć". Rozstrzygnięcie: wklejanie treści zostaje w MVP; ryzyko nawyku odnotowane, dodawanie przez adres poza pierwszą wersją.
- FR-005: Użytkownik może przeglądać listę zapisanych artykułów. Priority: must-have
  > Socrates: Rozważony kontrargument: „lista to nowe cmentarzysko zakładek — odtwarza nawyk, który produkt ma naprawić". Rozstrzygnięcie: lista zostaje, bo bez niej nie da się wskazać artykułu do testu ani wyłączyć go z losowania.
- FR-006: Użytkownik może wyłączyć artykuł z losowania pytań, zachowując dotychczasową historię odpowiedzi. Priority: must-have
  > Socrates: Rozważony kontrargument: „usunięcie kasuje historię, która zasila regułę doboru; ukrycie załatwia to samo taniej i odwracalnie". Rozstrzygnięcie: wymaganie zmienione — trwałe usuwanie artykułu wypada z MVP na rzecz wyłączenia z losowania.

### Pytania
- FR-007: Użytkownik otrzymuje zestaw pytań jednokrotnego wyboru wygenerowanych z treści dodanego artykułu. Priority: must-have
  > Socrates: Rozważony kontrargument: „rozpoznanie poprawnej odpowiedzi wśród wariantów jest łatwiejsze niż przypomnienie jej z pamięci — wynik może rosnąć, choć wiedza nie". Rozstrzygnięcie: format jednokrotnego wyboru zostaje; ograniczenie pomiaru przyjęte świadomie, jednoznaczna ocena jest w MVP ważniejsza.
- FR-008: Użytkownik może przejść test złożony z pytań do jednego wybranego artykułu, przy czym odpowiedzi z testu wykonanego bezpośrednio po dodaniu artykułu nie zasilają doboru pytań w kolejnych sesjach. Priority: must-have
  > Socrates: Rozważony kontrargument: „test tuż po lekturze mierzy pamięć krótkotrwałą i zanieczyszcza historię". Rozstrzygnięcie: wymaganie zmienione — wynik pierwszego testu jest informacją dla użytkownika, ale nie sygnałem dla reguły doboru.

### Sesja przekrojowa i wynik
- FR-009: Użytkownik może uruchomić jednym przyciskiem sesję o stałej liczbie pytań dobranych z całej swojej biblioteki; przy zbyt małej liczbie dostępnych pytań zamiast sesji dostaje komunikat, ile materiału brakuje. Priority: must-have
  > Socrates: Rozważony kontrargument: „na starcie nie ma z czego losować — przy dwóch artykułach sesja przekrojowa jest nieodróżnialna od testu do artykułu". Rozstrzygnięcie: wymaganie zmienione — dodany próg wejścia i czytelny komunikat zamiast pozornej sesji.
- FR-010: Użytkownik widzi po zakończonej sesji liczbę odpowiedzi poprawnych i błędnych. Priority: must-have
  > Socrates: Rozważony kontrargument: „sam licznik nie mówi, czego się douczyć — to satysfakcja, nie informacja". Rozstrzygnięcie: zostaje prosty licznik; wskazywanie błędnych pytań wraz z ich źródłem odłożone poza MVP (zapisane w otwartych pytaniach).
- FR-011: Użytkownik wracający do kolejnej sesji napotyka pytania dobrane na podstawie swoich wcześniejszych odpowiedzi. Priority: must-have
  > Socrates: Rozważony kontrargument: „reguła milczy przez pierwsze tygodnie — zanim uzbiera się historia, dobór jest nieodróżnialny od losowania". Rozstrzygnięcie: zostaje; okres rozgrzewania przyjęty jako koszt, próg z FR-009 częściowo go maskuje.

## Business Logic

**Aplikacja układa zestaw każdej sesji z pytań, na które użytkownik odpowiadał błędnie, dopełniając go losową próbką pytań już opanowanych, żeby te nie wypadły z obiegu.**

Reguła konsumuje dwa rodzaje sygnału z historii odpowiedzi użytkownika: odsetek odpowiedzi błędnych w całej dotychczasowej historii danego pytania oraz czas, jaki upłynął od ostatniego zadania tego pytania. Im wyższy odsetek błędów i im dawniej pytanie było zadane, tym większa szansa na jego pojawienie się. Odpowiedzi udzielone w teście wykonanym bezpośrednio po dodaniu artykułu nie liczą się do tego sygnału.

Wyjściem reguły jest gotowy zestaw pytań o stałej liczebności, ułożony w stałej proporcji: określona część miejsc przypada pytaniom słabszym, pozostałe — losowo dobranym z opanowanych. Pytanie odpowiadane poprawnie wielokrotnie pojawia się rzadziej, ale nigdy nie znika z puli — obietnicą produktu jest okresowe sprawdzenie się z całości zebranej wiedzy, nie tylko z jej trudnych fragmentów.

Użytkownik spotyka regułę w jednym miejscu: po naciśnięciu przycisku uruchamiającego sesję przekrojową. Nie wybiera zakresu ani trudności — dobór jest w całości decyzją aplikacji, a jedynym widocznym śladem jego działania jest to, które pytania wracają i jak często.

## Non-Functional Requirements

- Treść artykułu wklejona przez użytkownika służy wyłącznie wygenerowaniu pytań dla jego konta; nie jest udostępniana innym kontom ani wykorzystywana do innych celów.
- Powstawanie zestawu pytań nie ma twardego limitu czasu, ale przez cały czas trwania użytkownik widzi oznakę postępu, a po odejściu od ekranu może wrócić po gotowe pytania.
- Przejście do kolejnego pytania w trakcie sesji następuje bez zauważalnej zwłoki — sesja zachowuje rytm quizu.

## Timeline budget

3 tygodnie pracy po godzinach do pierwszej działającej wersji przepływu powyżej, bez twardego terminu zewnętrznego. Zakres został w fazie 3 przycięty do tego budżetu: administrator poza v1, brak zarządzania nazwanymi grupami, brak harmonogramu.

## Non-Goals

Funkcjonalne:

- **Nazwane grupy i kolekcje artykułów** — porządkowanie biblioteki w tematy to osobny problem; sesja przekrojowa czerpie z całości, więc MVP go nie potrzebuje.
- **Dodawanie artykułu przez adres lub wtyczkę do przeglądarki** — pobieranie i czyszczenie treści ze stron to osobny obszar przypadków brzegowych; MVP przyjmuje wyłącznie wklejony tekst.
- **Odpowiedzi własnymi słowami oceniane przez system** — ocena swobodnej odpowiedzi jest zawodna i kosztowna; MVP stoi na pytaniach jednokrotnego wyboru z jednoznacznym rozstrzygnięciem.
- **Zarządzanie kontami przez administratora** — decyzja z fazy 3; model ról w v1 jest płaski.
- **Współdzielenie zestawów pytań między kontami** — żadnego publikowania ani wymiany materiału.
- **Źródła inne niż tekst** — brak obsługi plików PDF, nagrań i wideo.

Niefunkcjonalne:

- **Działanie bez połączenia z siecią** — aplikacja wymaga połączenia; sesja offline nie jest celem pierwszej wersji.

## Open Questions

1. **Przypomnienia o sesji** — nie są ani wymaganiem, ani jawną granicą zakresu. Produkt obiecuje okresowe sprawdzanie się, ale nic nie inicjuje tego momentu poza decyzją użytkownika. Właściciel: autor. Blokuje: nie, ale wprost dotyka kryterium głównego (regularne powroty).
2. **Konkretne liczby w regule doboru** — stała liczba pytań w sesji oraz stała proporcja miejsc dla pytań słabszych i opanowanych zostały przyjęte jako kształt, bez wartości. Właściciel: autor, do ustalenia przy implementacji.
3. **Trwałe usuwanie artykułu** — MVP oferuje wyłącznie wyłączenie z losowania. Czy i kiedy potrzebne jest twarde usunięcie danych. Właściciel: autor.
4. **Wskazanie błędnych pytań po sesji** — świadomie odłożone; podsumowanie w v1 to sam licznik. Do rewizji po pierwszym miesiącu używania.
5. **Wdrożenie pod publicznym adresem** — otwarte od pierwotnego opisu pomysłu; nie zostało rozstrzygnięte w tej sesji i nie wpływa na zakres funkcjonalny MVP.
6. **Limit długości wklejanego tekstu** — bardzo długi artykuł może nie zmieścić się w jednym przetworzeniu. Czy produkt odmawia, dzieli tekst, czy generuje pytania z fragmentu i mówi o tym wprost. Właściciel: autor.
7. **Granica skalowania reguły** — przy bardzo dużej bibliotece obietnica „sprawdzenia się z całości" przestaje działać, bo pytania opanowane wracałyby zbyt rzadko; wówczas wróci temat podziału materiału na obszary. Obserwacja z fazy 6, nie decyzja.

## Quality cross-check

Kontrola przeprowadzona 2026-09-17. Wszystkie elementy obecne: kontrola dostępu, logika biznesowa w jednym zdaniu, artefakty projektu, budżet czasu, granice zakresu. Status: `accepted`.

Odnotowane ryzyko (nie luka w dokumencie): kryterium główne opiera się na regularnych powrotach do sesji, a produkt nie ma żadnego mechanizmu inicjującego ten powrót. Świadomie pozostawione jako otwarte pytanie nr 1.

