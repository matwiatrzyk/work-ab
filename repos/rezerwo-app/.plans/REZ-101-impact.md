# REZ-101: Mapa zależności zmiany początku tygodnia

Zmiana: tydzień biura zaczyna się w poniedziałek o 06:00 czasu lokalnego (dotąd w kodzie i definicjach: poniedziałek 00:00). Koniec wyłączny, strefa każdego biura osobno. Źródło reguły: `.plans/REZ-101.md` (OpenWiki, `finance-week`).

Stan: analiza statyczna, bez zmian w kodzie, bez uruchamiania testów. Legenda: **[Ustalenie]** = zweryfikowane w kodzie lub w plikach; **[Przypuszczenie]** = wniosek, którego nie sprawdzono.

## Ustalenia ogólne

- **[Ustalenie]** W całym kodzie nie ma dziś żadnej implementacji "poniedziałek 06:00". Wszystkie istniejące granice tygodnia to poniedziałek 00:00 lokalnie (albo data bez godziny).
- **[Ustalenie]** `GET /rooms` nie liczy dziś żadnych rezerwacji. Nowe pole `weekly_booking_count` jest w całości nowym kodem.
- **[Ustalenie]** `Rezerwo.Finance.Weeks.dll` (`api/lib/`) nie ma kodu źródłowego w repo. Lista symboli z `strings`: `FinanceWeek`, `LocalDay`, `FollowingMidnightUtc`, `get_DayOfWeek`. Żaden nie wygląda na "początek tygodnia 06:00". Lista jest częściowa, bo `strings` nie dekompiluje.

## 1. rezerwo-app

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.List` | **[Ustalenie]** Główne miejsce zmiany. Trzeba wstrzyknąć `TimeProvider`, pobrać strefę biura (dziś `RoomRow` jej nie ma, a zapytanie nie łączy `offices`), policzyć granice per biuro i zliczyć `bookings` ze `status='confirmed'` po `starts_at_utc`. Dziś klasa ma konstruktor `(Db db)`. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomRow` (`file sealed record`) | **[Ustalenie]** Potrzebne pole ze strefą czasową (`offices.time_zone`) albo osobne zapytanie. Rekord jest prywatny dla pliku. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | `Room` | **[Ustalenie]** Dodanie `weekly_booking_count` (int). `Room` służy tylko do `List` według `.plans`. Nie sprawdzałem, czy `AdminRoomsController` też go zwraca. Plan każe nie zmieniać odpowiedzi administracyjnych. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `Availability`, `FinanceWeek.LocalDay`, `FollowingMidnightUtc` | **[Ustalenie]** Nie zmieniać. To granice doby lokalnej (północ do północy), a nie tygodnia. Plan w `.plans/REZ-101-changes.md` każe użyć `FinanceWeek.LocalDay` do granic tygodnia, co nie pasuje do reguły. Zob. `.plans/REZ-101.md`, sekcja "Uwagi i sprzeczności". |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` | **[Ustalenie]** Istniejące okno tygodnia: poniedziałek 00:00 lokalnie, +7 dni. **Kuszące, ale błędne do reużycia bez zmiany**: dałoby 00:00, nie 06:00. **[Ustalenie]** W `api/src` nie ma żadnego wywołania, używa go tylko `OccupancyWindowTests`. Zmiana jego zachowania łamie ten test. Zostawienie go bez zmian daje w repo dwie różne definicje tygodnia. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs` | `Office_local_midnight_rotates_the_bucket` | **[Ustalenie]** Przypina rotację tygodnia o północy Warszawy (`2026-12-13T23:00:00Z`). Przy zmianie `ForOffice` na 06:00 test padnie, i to poprawnie. Nie wolno go "dopasować", by ukryć regresję (reguła w `AGENTS.md`). |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `OccupancyCacheKey.ForOffice` | **[Ustalenie]** Klucz kubełka tygodnia z epoką `2025-01-06` i `localDate` (sama data, bez godziny). **[Ustalenie]** Nigdzie nie wywołany w `api/src`. **[Przypuszczenie]** Gdyby cache zliczeń sal używał tego klucza, kubełek zmieniałby się o 00:00, a nie o 06:00. Między 00:00 a 06:00 w poniedziałek mógłby zwracać zliczenie starego tygodnia. Dziś bez skutku. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `BookingExportKey.Build` | **[Ustalenie]** Klucz `ISOWeek` według daty lokalnej (tydzień ISO, poniedziałek 00:00). Moduł `Billing` wymaga testów opisujących obecne zachowanie. Nie zmieniać. **[Przypuszczenie]** Rozbieżność z nową regułą jest zamierzona (inny cel: rozliczenia). Nie rozstrzygnięto tego w żadnym dokumencie. |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs` | `NextWeeklyOccurrence` | **[Ustalenie]** `+7 dni` od poprzedniego wystąpienia, bez zakotwiczenia w początku tygodnia. Niezależne od zmiany. |
| `api/src/Rezerwo.Api/Maintenance/AuditRetention.cs` | `Retention` (4×7 dni) | **[Ustalenie]** Okno kroczące, niezależne od początku tygodnia. |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs` | `ApiFactory.Clock` (`FakeTimeProvider`) | **[Ustalenie]** Domyślny zegar `2026-12-01T09:00:00Z` (wtorek). Tydzień biura zaczął się wtedy w poniedziałek 2026-11-30 06:00 lokalnie. Plan każe ustawić zegar wcześniej niż ta data. Zmiana nie wpływa na istniejące testy, o ile nie zmienią zegara. |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs` | test `/rooms?officeId=2` (Tejo) | **[Ustalenie]** Wyszukuje salę po `name`, nie porównuje pełnego zestawu pól. Dodatkowe pole go nie łamie. |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | (nowy plik) | **[Ustalenie]** Do dodania zgodnie z planem. Obejmuje granice 06:00 dla Warszawy i Lizbony (strefy różnią się o 1 h w UTC). |
| `web/packages/api-client/src/index.ts` | typ `Room` | **[Ustalenie]** Typ nie ma pola licznika i używa camelCase (`hourlyRateMinor`), a API zwraca snake_case. Dodatkowe pole w JSON go nie zepsuje. UI jest poza zakresem REZ-101. **[Przypuszczenie]** Nie sprawdziłem, gdzie klient mapuje odpowiedź `/rooms`. |

## 2. rezerwo-e2e

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `tests/api-rooms.spec.ts` | test `GET /rooms zwraca uzgodniony zestaw pól sali` | **[Ustalenie]** **Padnie po dodaniu pola.** Porównuje `Object.keys(room).sort()` z dokładną listą 7 pól. `weekly_booking_count` jej nie ma. To zamierzona zmiana kontraktu, więc test trzeba świadomie zaktualizować (a nie osłabiać). `rezerwo-e2e/AGENTS.md` zabrania wdrażania zmian domenowych w tym repo, ale aktualizacja oczekiwań kontraktu to osobna decyzja. |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | **[Ustalenie]** Zakłada granicę tygodnia o `2026-12-13T23:00:00Z` (poniedziałek 00:00 Warszawy) i pole `bookings_in_week`. Przy 06:00 granica to `2026-12-14T05:00:00Z`. Fixture dziś nie jest importowany przez żaden spec w `tests/` (sprawdziłem tylko nazwy w `tests/*.spec.ts`, nie wykonałem pełnego grepa importów). **[Przypuszczenie]** Jest kontraktem referencyjnym dla innych systemów. Jeśli tak, wartości `22:59:59Z` i `23:00:00Z` przestaną opisywać granicę. |
| `tests/fixtures/dashboard-calendar.ts` | `dashboardCalendar` (`firstDayOfWeek: 1`, `endDateInclusive: true`) | **[Ustalenie]** Poniedziałek jako pierwszy dzień i koniec włącznie. Nie ma w nim godziny. **[Przypuszczenie]** Dotyczy tylko wyświetlania kalendarza, więc godzina 06:00 go nie dotyka. `endDateInclusive: true` kontrastuje z końcem wyłącznym w regule (inne pojęcie, ale łatwo je pomylić). |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | **[Ustalenie]** Wiersze tygodniowe kluczowane samą datą poniedziałku (`2026-12-07`). Brak godziny, więc reguła 06:00 jest tu niewyrażalna. **[Przypuszczenie]** Eksport finansowy może wymagać osobnej decyzji. |
| `tests/fixtures/admin-kpi.json` | `summaryGroups` (`2026-P52`, `2026-P53`), `nextGroupAt: 2027-01-04T00:00:00+01:00` | **[Ustalenie]** Grupy tygodniowe zmieniają się w poniedziałek o 00:00. Spójne z `BookingExportKey` (tydzień ISO). **[Przypuszczenie]** Jeśli "finance week" miałby obejmować też te grupy, zmieniłby się `nextGroupAt` na 06:00. Dokument reguły tego nie rozstrzyga. |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | **[Ustalenie]** Serie co 7 dni od daty. Niezależne. |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | tabela sal w panelu | **[Ustalenie]** Kolumny panelu: Sala, Pojemność, Stawka, Wyposażenie. Brak licznika, więc nietknięte (UI poza zakresem). |

## 3. rezerwo-reports

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `definicje.md` | sekcje "Week" i "Bookings in a week" | **[Ustalenie]** Definiuje tydzień jako poniedziałek 00:00 do końca niedzieli i stwierdza, że inne systemy pokazujące te liczby mają dawać te same wyniki. Po REZ-101 API (06:00) i raport (00:00) mają **dwie różne definicje**. Do rozstrzygnięcia: aktualizacja definicji albo zgoda na rozbieżność. |
| `definicje.md` | "Field name in other systems" | **[Ustalenie]** Wymaga nazwy `bookings_in_week` dla pola API. `.plans/REZ-101.md` mówi `weekly_booking_count`. Sprzeczność nazw między planem a definicjami. Ticket nazwy nie podaje. |
| `raport_tygodniowy.py` | `_week_bounds` | **[Ustalenie]** `time.min` (00:00) dla poniedziałku i następnego poniedziałku. Granice w UTC liczone przez `astimezone`. Dla zgodności z API wystarczyłoby `time(6, 0)`. |
| `raport_tygodniowy.py` | `rows_for_report` (domyślny dzień: `now_utc.astimezone(zone).date()`) | **[Ustalenie]** Wybór tygodnia po **dacie** lokalnej. Po zmianie w poniedziałek między 00:00 a 06:00 data wskazywałaby już nowy tydzień, a zgodnie z regułą trwa jeszcze stary. Trzeba wybierać tydzień po momencie, nie po dacie. |
| `raport_tygodniowy.py` | `main`, `--tydzien` | **[Ustalenie]** `--tydzien` przyjmuje "dowolny dzień tygodnia". W poniedziałek jest niejednoznaczne, bo sama data nie mówi, czy chodzi o czas przed czy po 06:00. Przy zmianie trzeba uzgodnić, że poniedziałek = tydzień zaczynający się tego dnia. |
| `tests/test_raport.py` | `test_report_shows_new_week_at_0030_on_monday_office_time` | **[Ustalenie]** **Padnie**, jeśli raport przejdzie na 06:00. Test zakłada nowy tydzień o 00:30 w poniedziałek. |
| `tests/test_raport.py` | `test_boundary_and_dst_week_end_are_local_boundaries` | **[Ustalenie]** **Padnie** (granica `22:59:59Z`/`23:00:00Z`). Obejmuje też zmianę czasu `2026-03-29` (granica `21:59:59Z`/`22:00:00Z`). Przy 06:00 granice DST przesuną się o 6 h. |
| `tests/test_raport.py` | `counts`, `test_report_uses_starts_not_created_at`, test anulowanych | **[Przypuszczenie]** Rezerwacje o 09:00Z i późniejsze dalej mieszczą się w tych samych tygodniach, więc prawdopodobnie przejdą. Nie uruchamiałem. |
| `sql/office_utilization.sql` | `date_trunc('week', ...)` | **[Ustalenie]** Pierwszy dzień tygodnia = poniedziałek 00:00. Składnia PostgreSQL i tabela `booking_fact`, których nie ma w schemacie SQLite aplikacji (`AGENTS.md` raportów wymaga schematu SQLite). Nie da się wyrazić 06:00 przez `date_trunc`. |
| `sql/manager_digest.sql` | `date_from`, `booking_day_local` | **[Ustalenie]** Agreguje po lokalnym **dniu** (`room_occupancy_day`). Granica 06:00 jest w nim niewyrażalna, bo rezerwacje są już zsumowane do dnia. |
| `sql/room_history.sql` | `strftime('%Y-P%W', ...)` | **[Ustalenie]** Okres po tygodniu `%W` (poniedziałek 00:00, po dniu lokalnym). Ta sama granica doby co wyżej. |
| `exports/finance_partition.py` | `partition_key`, `_EPOCH` | **[Ustalenie]** Partycje tygodniowe od `2025-01-06`, po samej dacie. Test `test_export_contract.py` pilnuje rotacji w poniedziałek (`2025-01-13`). **[Przypuszczenie]** Podobnie jak `OccupancyCacheKey`: godzina 06:00 nieobecna. |
| `sql/data_freshness.sql`, `exports/rolling_activity.py` | `-7 days`, `last_week_activity` | **[Ustalenie]** Okna kroczące, niezależne od początku tygodnia. |

## Rozbieżność, która pewnie nie ma skutku liczbowego (przypuszczenie)

- **[Ustalenie]** `context/foundation/zlote-reguly.md`, pkt 3: rezerwacje mieszczą się w godzinach pracy biura 08:00 do 20:00 w jego strefie.
- **[Przypuszczenie]** Jeśli ta reguła jest wymuszona w `BookingService` (nie sprawdzałem), to nie powinno być rezerwacji z początkiem między 00:00 a 06:00 w poniedziałek. Wtedy przesunięcie z 00:00 na 06:00 nie zmienia liczb dla realnych danych i różni tylko granice w testach oraz pojedyncze dane seedowe. Do sprawdzenia przed przyjęciem, że rozbieżność API i raportu jest nieszkodliwa.

## Otwarte pytania (do decyzji uczestnika)

1. Czy raport (`rezerwo-reports`) i `definicje.md` mają przejść na 06:00? To wpływa na wniosek "inne systemy dają te same wyniki". REZ-101 obejmuje tylko API.
2. Nazwa pola: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, raport JSON)?
3. Czy `OccupancyWindow.ForOffice` ma zostać nieużywane, być zmienione, czy zostać zastąpione nowym helperem?
4. Czy "finance week" obejmuje też klucze rozliczeniowe (`BookingExportKey`, `admin-kpi.json`)?
5. Aktualizacja `tests/api-rooms.spec.ts` w `rezerwo-e2e`: w tym zadaniu czy osobno?

## Czego nie sprawdzałem

- Nie uruchamiałem testów w żadnym z trzech repo.
- Nie dekompilowałem `Rezerwo.Finance.Weeks.dll`.
- Nie czytałem `BookingService`, `AdminRoomsController`, `OfficesController` ani seedów.
- Nie szukałem importów fixtures w e2e innych niż nazwy w `tests/*.spec.ts`.
- Nie czytałem `backup/`.
