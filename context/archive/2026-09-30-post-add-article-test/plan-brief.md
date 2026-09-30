# Test do artykułu zaraz po dodaniu (S-03) — Plan Brief

> Full plan: `context/changes/post-add-article-test/plan.md`

## What & Why

Po wygenerowaniu pytań użytkownik przechodzi test do artykułu i widzi wynik (US-01, FR-008). Odpowiedzi z pierwszego testu mierzą pamięć krótkotrwałą, więc zapisujemy je z `is_post_add = true` i nie zasilą doboru pytań (FR-011). Ta migracja jako pierwsza tworzy tabelę odpowiedzi — rozróżnienia nie da się odtworzyć później, a rollback obrazu nie cofa schematu.

## Starting Point

Po S-02 artykuł ma 5–10 pytań z losowo potasowanymi wariantami, ale nie ma żadnej tabeli testów ani odpowiedzi. `GET /api/articles/{id}` zwraca pytania razem z `correctOptionIndex`, a ekran artykułu pokazuje klucz (uwaga F5 z przeglądu S-02).

## Desired End State

Po `Ready` strona artykułu pokazuje liczbę pytań i „Start test”, bez treści pytań. Test na `/tests/:id` idzie pytanie po pytaniu: serwer ocenia każdą odpowiedź i dopiero wtedy ujawnia poprawny wariant. Na końcu użytkownik widzi „N correct, M incorrect” z informacją, że test po dodaniu nie wpływa na dobór. Przerwany test wznawia się („Continue test”), a ukończony zostawia wynik na stronie artykułu.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Który test jest post_add | Pierwszy rozpoczęty test artykułu, decyduje serwer | Prosta, niepodrabialna z klienta reguła; w najgorszym razie gubi jeden sygnał zamiast zanieczyścić historię. |
| Przerwany test | Wznowienie od pierwszego pytania bez odpowiedzi; start zwraca nieukończony test | Porzucenie testu nie może obejść reguły FR-008. |
| Przebieg testu | Pytanie po pytaniu, ocena na serwerze, natychmiastowa informacja zwrotna | Rytm quizu, każda odpowiedź od razu w bazie, wzorzec dla S-05. |
| Podgląd z kluczem | Usunięty; szczegóły artykułu dają `questionCount` i podsumowanie testu | Klucz nigdy nie trafia do przeglądarki przed odpowiedzią (F5). |
| Wejście do testu | Przycisk „Start test” na stronie artykułu | Test nie startuje bez decyzji użytkownika; działa też po powrocie. |
| Kolejne testy | API tak (`is_post_add = false`), przycisk w UI dopiero w S-04 | Reguła post_add kompletna i przetestowana w jednym miejscu. |
| Ekran wyniku | Licznik + zdanie o post_add | FR-010; wskazanie błędnych pytań jest poza MVP. |
| Model danych | Ogólny `TestSession` + zamrożona lista `TestSessionQuestion` + `Answer` z `is_post_add` | S-05 użyje tych samych tabel bez migracji kształtu. |
| Gwarancje w bazie | Indeksy częściowe: jeden test post_add i jeden nieukończony test na artykuł; FK złożony odpowiedź → pytanie testu; `xmin` na teście | Dwie karty i równoległe odpowiedzi nie złamią reguły ani ukończenia. |

## Scope

**In scope:**
- encje `TestSession`, `TestSessionQuestion`, `Answer` pod barierą, migracja `AddTestSessions` z `answers.is_post_add boolean not null`;
- `POST /api/articles/{id}/tests`, `GET /api/tests/{id}`, `POST /api/tests/{id}/answers`; szczegóły artykułu bez klucza;
- ekran `/tests/:id`, strona artykułu ze Start / Continue / wynikiem;
- testy migracji, izolacji, reguły post_add, wyścigów; aktualizacja CLAUDE.md i `rewise.http`.

**Out of scope:** przycisk kolejnego testu i test z listy (S-04), sesja przekrojowa i dobór (S-05/S-06), lista błędnych pytań po teście, zmiana udzielonej odpowiedzi, limit testów, automatyczne przejście do testu.

## Architecture / Approach

Start testu tworzy `TestSession` (`IsPostAdd` = artykuł nie ma jeszcze testu) i zamraża pytania artykułu według `Position` — albo zwraca istniejący nieukończony test. Każda odpowiedź to jeden `POST`: serwer sprawdza, że pytanie należy do testu i nie ma odpowiedzi, zapisuje `Answer` z `IsPostAdd` skopiowanym z testu, ocenia, a przy ostatnim pytaniu stempluje `CompletedAt` w tym samym `SaveChanges`. Klient dostaje poprawny wariant tylko w odpowiedzi na swoją odpowiedź.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Model danych i migracja | Trzy encje, migracja z `is_post_add not null`, indeksy częściowe, testy migracji i izolacji | Migracja bez kolumny lub z domyślną wartością — nie do naprawienia dla zapisanych danych |
| 2. Endpointy testu | Start/wznowienie, odczyt bez klucza, ocena odpowiedzi, szczegóły artykułu bez pytań | Wyścig dwóch startów tworzy test bez flagi obok testu post_add |
| 3. Frontend i dokumentacja | Ekran testu z informacją zwrotną i wynikiem, strona artykułu, CLAUDE.md | Klucz wraca do DOM przez stary kod ekranu artykułu |

**Prerequisites:** S-02 zaimplementowane (jest; lokalnie generator `Sample`); Docker do testów.
**Estimated effort:** ~2–3 sesje, 3 fazy.

## Open Risks & Assumptions

- Test po 3 dniach od dodania też jest post_add — przyjęte świadomie (reguła „pierwszy test”).
- S-05 zakłada, że sesja przekrojowa zmieści się w tym samym kształcie (`ArticleId = null`, lista pytań z wielu artykułów); jeśli nie, dojdzie migracja rozszerzająca, nie zmieniająca `is_post_add`.
- Informacja zwrotna po każdym pytaniu może wpływać na kolejne odpowiedzi — akceptowalne, bo test post_add i tak nie zasila doboru.

## Success Criteria (Summary)

- Autor zaraz po wygenerowaniu pytań przechodzi test i widzi licznik poprawnych i błędnych, bez wcześniejszego wglądu w klucz.
- Odpowiedzi pierwszego testu każdego artykułu mają w bazie `is_post_add = true`, kolejnych — `false`, co potwierdzają testy.
- Żadne konto nie widzi testów ani odpowiedzi innego konta.
