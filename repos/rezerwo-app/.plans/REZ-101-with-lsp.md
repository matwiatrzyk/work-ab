# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem i LSP)

Status: plan zweryfikowany z kodem; nic jeszcze nie zaimplementowano.
Podstawa: `.plans/REZ-101.md` i `.plans/REZ-101-changes.md` sprawdzone z kodem w `api/` i `api/lib/`. Symbole C# sprawdzono poleceniem `csharp-definition` (Docker LSP) oraz sondą refleksji na `api/lib/Rezerwo.Finance.Weeks.dll`.

Zgodnie z `AGENTS.md` nie odczytywałem reguły tygodnia z OpenWiki w tej sesji. Reguła „poniedziałek 06:00 lokalnie, koniec wyłączny, strefa każdego biura osobno, tylko potwierdzone, według `starts_at_utc`” jest przejęta z oryginalnego planu i niezweryfikowana ze źródłem. Zweryfikowałem tylko jej zgodność z kodem.

## Co potwierdza kod

- `GET /rooms` to `RoomsController.List` (`api/src/Rezerwo.Api/Rooms/RoomsController.cs:14`). Filtry: `officeId` w SQL, `equipment` w pamięci z `StringComparer.OrdinalIgnoreCase`. Zapytanie ma `is_active=1`, więc nieaktywne sale (np. Bzura) i tak nie trafiają na listę.
- Typ odpowiedzi to `Room` (`Rooms/RoomModels.cs:3`), używany **tylko** przez `List`. Grep po `api/src`, `api/tests` i `api/tools` pokazuje jedyne użycie: `RoomsController.List` (zwrot i `new Room(` w linii 35). `AdminRoomsController` i `Availability` go nie używają, więc dodanie pola nie dotyka innych tras.
- `RoomRow` to `file sealed record` w `RoomsController.cs:78`. Trzeba go rozszerzyć o strefę biura, bo kolumny `time_zone` nie ma w `rooms` (jest w `offices.time_zone`).
- `TimeProvider` jest zarejestrowany jako singleton (`Program.cs:10`). Testy podmieniają go na `ApiFactory.Clock` (`FakeTimeProvider`, domyślnie `2026-12-01T09:00:00Z`). `RoomsController` go jeszcze nie wstrzykuje (konstruktor `RoomsController(Db db)`).
- Kolumny `bookings.starts_at_utc` i `status` to TEXT. Wszystkie zapisy (`BookingService`, seed) przekazują `DateTime` z `.UtcDateTime`, więc format jest spójny. Porównania `starts_at_utc >= @start AND starts_at_utc < @end` z parametrami `DateTime` (UTC) działają tak samo jak w `Availability` (`RoomsController.cs:63-72`). Statusy w seedzie: `confirmed` i `cancelled`.
- Seed: biuro 1 Warszawa (`Europe/Warsaw`), biuro 2 Lizbona (`Europe/Lisbon`). Sale 1–6 w Warszawie (6 nieaktywna), 7–9 w Lizbonie.

## Korekty względem oryginalnego planu

### 1. `FinanceWeek` istnieje i nie robi tego, co opisuje `REZ-101-changes.md`

`FinanceWeek` (`Rezerwo.Finance.Weeks`) pochodzi z zewnętrznej biblioteki `api/lib/Rezerwo.Finance.Weeks.dll` (referencja w `Rezerwo.Api.csproj:8`). Nie ma źródeł w `api/src`, więc grep po kodzie go nie znajdzie. LSP pokazuje trzy publiczne metody:

- `DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`
- `DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)`
- `(DateTime, DateTime) Bounds(DateOnly date, TimeZoneInfo zone)`

Sonda zachowania (Warszawa i Lizbona, grudzień 2026):

- `LocalDay` zwraca **datę lokalną** (`DateOnly`), nie chwilę UTC. Sformułowanie z oryginalnego planu („użyj `LocalDay` jako chwili UTC”) jest błędne.
- `Bounds(date, zone)` zwraca parę `DateTime` z `Kind=Unspecified`, czyli **lokalny czas ścienny**, nie UTC: poniedziałek 06:00 → następny poniedziałek 06:00. Dla Warszawy i Lizbony wynik jest identyczny. Dla dowolnego dnia tygodnia zwraca tydzień, który zawiera ten dzień (niedziela 13.12 → 07.12–14.12; środa 16.12 → 14.12–21.12). Zakres obejmuje DST (23.03–30.03.2026 bez przesunięcia o 168 h).
- Bounds nie uwzględnia godziny, tylko datę. Poniedziałek 14.12 o 03:00 lokalnie ma `LocalDay` = 14.12, więc `Bounds` dałoby tydzień od 14.12 06:00, choć bieżący tydzień zaczął się 07.12 06:00. Trzeba to obsłużyć osobno (krok 3).
- `FollowingMidnightUtc` to północ lokalna następnego dnia w UTC. Służy do `Availability` i nie nadaje się do granic tygodnia.

Wniosek: `Bounds` realizuje regułę 06:00/7 dni lokalnie, ale zwraca czas lokalny. Granice **trzeba przeliczyć na UTC** przez `TimeZoneInfo.ConvertTimeToUtc(dt, zone)`. Oryginalne „porównaj bezpośrednio z `starts_at_utc` bez przeliczania strefy” dałoby błąd 1–2 h w obu biurach.

### 2. `OccupancyWindow.ForOffice` to pułapka

`Rooms/OccupancyWindow.cs:5` liczy tydzień od poniedziałku **00:00** lokalnie i ma test (`OccupancyWindowTests`). Nie jest używany przez `RoomsController` ani żaden inny kod w `api/src`. Nie używaj go dla REZ-101 (zła godzina startu), nie zmieniaj go i nie zmieniaj jego testu.

### 3. Brak zgodności z testem e2e

`../rezerwo-e2e/tests/api-rooms.spec.ts` asertuje **dokładny zestaw kluczy** `Room` (`capacity, equipment, hourly_rate_minor, id, is_active, name, office_id`). Dodanie `weekly_booking_count` złamie ten test. Zmiana jest zamierzona, więc test trzeba zaktualizować (dodać `weekly_booking_count`). `rezerwo-e2e/AGENTS.md` zabrania domenowych zmian w tym repo, ale to aktualizacja kontraktu testu, nie logika domenowa. Do potwierdzenia z uczestnikiem przed zmianą. Plan oryginalny tego nie wymienia.

### 4. Nazwa pola w JSON

`Room` używa nazw snake_case jako nazw właściwości (`office_id`, `hourly_rate_minor`). Nowe pole `int weekly_booking_count` w tym samym stylu da klucz `weekly_booking_count` bez dodatkowej konfiguracji. Sprawdź to w teście HTTP odczytującym surowy JSON.

## Poprawione kroki implementacji

1. `RoomsController`: zmień konstruktor na `RoomsController(Db db, TimeProvider time)`.
2. Zapytanie w `List`: dołącz `offices` (`JOIN offices o ON o.id=r.office_id`) i pobierz `o.time_zone`. Rozszerz `RoomRow` o `string time_zone`. Zachowaj `is_active=1` i filtr `officeId`.
3. Dla każdej unikalnej strefy (maks. 2 biura) wyznacz granice raz:
   - `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`; `now = time.GetUtcNow()`.
   - `day = FinanceWeek.LocalDay(now, zone)`; `(s, e) = FinanceWeek.Bounds(day, zone)`.
   - `startUtc = TimeZoneInfo.ConvertTimeToUtc(s, zone)`. Jeśli `now < startUtc` (poniedziałek przed 06:00), użyj `FinanceWeek.Bounds(day.AddDays(-1), zone)` i przelicz ponownie.
   - `endUtc = TimeZoneInfo.ConvertTimeToUtc(e, zone)`.
   - Początek włącznie, koniec wyłącznie.
4. Zliczanie: jedno zapytanie grupujące, np. `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end GROUP BY room_id`, wykonane osobno dla każdej strefy z jej granicami (`.UtcDateTime`). Wynik jako słownik `room_id → count`. Sale bez wpisu dostają `0` (`GetValueOrDefault`).
5. Mapowanie: dodaj `int weekly_booking_count` do `Room` jako ostatni parametr. Zaktualizuj `new Room(...)` w `List`. To jedyne wywołanie konstruktora w kodzie i testach.
6. Nie zmieniaj `Availability`, `OccupancyWindow`, `Billing`, tras administracyjnych.

## Testy: `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy plik)

- Użyj `ApiFactory` i `Clock.SetUtcNow(...)` (lub `AdjustTime`, jeśli to jest używane w repo; w `FakeTimeProvider` dostępne są oba). Domyślny czas fabryki (`2026-12-01`) jest we wtorek; ustaw zegar jawnie, bo seed dodaje rezerwacje względem `now` w chwili startu.
- Dane: wstaw własne rezerwacje do SQLite fabryki (izolowana baza w katalogu tymczasowym), z przypisanymi `room_id`. Seed zawiera rezerwacje w poprzednim miesiącu i 20 „nadchodzących” od jutra, więc asercje liczników podawaj dla konkretnych sal z kontrolowanych danych, nie dla całej listy.
- Odczyt: `GET /rooms` z nagłówkiem `X-User-Id`, parsowanie `JsonElement` (bez nowego typu C#), asercja po `id` sali.
- Przypadki:
  - Warszawa (UTC+1) i Lizbona (UTC+0) w chwili między granicami; granice w UTC różnią się o 1 h (poniedziałek 06:00 lokalnie = 05:00Z w Warszawie, 06:00Z w Lizbonie w grudniu).
  - Początek tygodnia: rezerwacja o dokładnie 06:00 lokalnie liczy się; o 05:59 lokalnie wcześniejszego tygodnia (poprzedni tydzień) nie.
  - Koniec: rezerwacja o dokładnie 06:00 następnego poniedziałku nie liczy się.
  - Rezerwacja zaczęta przed tygodniem i nachodząca na niego nie liczy się.
  - `cancelled` nie liczy się; sala bez rezerwacji ma `0` i jest na liście.
  - Poniedziałek przed 06:00 lokalnie (np. 05:30 lokalnie) liczy poprzedni tydzień.
  - Filtry `officeId` i `equipment` bez rozróżniania wielkości liter (np. `TABLICA`).
  - Zakres, który obejmuje zmianę czasu (np. Warszawa, tydzień z 29.03.2026), pokazuje 7 dni lokalnie, nie 168 h.
- Zaktualizuj `../rezerwo-e2e/tests/api-rooms.spec.ts` o nowe pole (po akceptacji, patrz punkt 3).
- Uruchom `./check.sh api`.

## Ryzyka i otwarte kwestie

- Reguła tygodnia pochodzi z OpenWiki w oryginalnym planie. Nie została tu zweryfikowana ze źródłem. Jeśli uczestnik połączy MCP, warto potwierdzić 06:00 i koniec wyłączny.
- `FinanceWeek` to binarna biblioteka bez źródeł w repo. Zachowanie `Bounds` zweryfikowano sondą na grudzień 2026 i marzec 2026, nie analizą kodu. Testy wyznaczają jego kontrakt.
- Wydajność: liczenie raz na strefę, grupowanie w SQL. Indeks `ix_bookings_room_time (room_id, starts_at_utc, ends_at_utc)` obsługuje zapytanie wystarczająco dla tej skali.
