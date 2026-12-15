# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: poprawiony szkic. Oryginały `.plans/REZ-101.md` i `.plans/REZ-101-changes.md` nie zostały zmienione.
Weryfikacja: ręczny przegląd kodu (`api/src`, `api/tests`, `api/db/migrations`), bez LSP i bez uruchamiania `./check.sh`.

## Wynik weryfikacji (skrót)

| Zapis w oryginale | Stan w kodzie | Ocena |
|---|---|---|
| „`FinanceWeek` nie ma definicji w repo” | Klasa jest w binarnej bibliotece `api/lib/Rezerwo.Finance.Weeks.dll` (referencja w `Rezerwo.Api.csproj`), więc nie ma jej w źródłach. W DLL widać tylko `LocalDay` i `FollowingMidnightUtc`. Używa ich wyłącznie `RoomsController.Availability`. | Poprawka: nie jest „brakująca”, tylko zewnętrzna. Nadal nie nadaje się do reguły 06:00 (`FollowingMidnightUtc` = północ). |
| `changes.md`: „użyj `FinanceWeek.LocalDay(now, zone)` jako chwili UTC” | `LocalDay` przyjmuje `DateTimeOffset` i zwraca dzień lokalny (w `Availability` wynik jest przekazywany do `FollowingMidnightUtc`). Nie jest to chwila UTC ani poniedziałek 06:00. | **Błędne.** Nie używać. |
| Krok 2: „dla każdego biura wyznacz granice” | Zgodne z kodem: strefa to `offices.time_zone`, seed ma `Europe/Warsaw` (biuro 1) i `Europe/Lisbon` (biuro 2). | OK, ale granice liczymy raz na biuro, nie na salę. |
| Krok 6: „zmapuj na `Room` w `List`” | `Room` (`RoomModels.cs`) jest rekordem pozycyjnym, `List` jest jedynym miejscem `new Room(...)`. `AdminRoomsController` używa `RoomRequest` i zwraca `{ id }`, nie `Room`. | OK. Dodanie parametru do `Room` jest bezpieczne dla innych tras. |
| Wstrzyknięcie `TimeProvider` | `TimeProvider` jest zarejestrowany w `Program.cs`, a `ApiFactory` podmienia go na `FakeTimeProvider` (`Clock`, start `2026-12-01T09:00:00Z`). | OK. Konstruktor: `RoomsController(Db db, TimeProvider time)`. |
| `RoomRow` „projekcja strefy” | `RoomRow` to `file sealed record` w `RoomsController.cs`, bez strefy. Zapytanie nie łączy z `offices`. | Trzeba dodać `JOIN offices` i pole `time_zone` do `RoomRow`. |
| Wspomniane „kroki 2–3 nie przeliczają strefy” | Rzeczywiście granice trzeba samemu przeliczyć na UTC. | Patrz „Granice tygodnia”. |

Pominięte w oryginale (znalezione w kodzie):

1. **Istnieje `OccupancyWindow.ForOffice`** (`api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs`) z logiką „poniedziałek–poniedziałek lokalnie”, ale o **północy**, nie o 06:00. Nie jest używana w żadnym kontrolerze (tylko w `OccupancyWindowTests`). Nie wolno jej po prostu użyć, bo daje złe granice. Zmiana jej zachowania zepsułaby `OccupancyWindowTests`. Rekomendacja: nowa, osobna metoda/klasa pomocnicza (np. `FinanceWeekWindow` w `Rooms/`) albo prywatna metoda w kontrolerze. Nie modyfikować `OccupancyWindow`.
2. **Błąd w `OccupancyWindow`, którego nie kopiować:** `ConvertTimeToUtc(start, zone)` dla `DateTime` z `Kind=Unspecified` jest poprawne, ale `.Date` z `ConvertTime(now, zone)` zwraca `Unspecified`, więc kopiując wzorzec uważaj na `DateTimeKind`. Dla 06:00 trzeba dodać `AddHours(6)` do daty lokalnej i dopiero wtedy przeliczać na UTC.
3. **Porównania dat to porównania tekstu w SQLite.** `starts_at_utc` jest `TEXT`. Parametry `DateTime` są zapisywane przez `Microsoft.Data.Sqlite` jako `yyyy-MM-dd HH:mm:ss`, tak samo jak w `Availability` (`start = localStart.UtcDateTime`). Granice przekazuj jako `DateTime` UTC (`.UtcDateTime`), tak jak w istniejących zapytaniach. Nie przekazuj `DateTimeOffset` (handler konwertuje do `UtcDateTime`, więc też działa, ale `string` ISO z `Z` by się nie zgadzał). Dane testowe wstawiaj tym samym formatem.
4. **Seed dodaje rezerwacje względem `now` z zegara** (`SeedAsync(time)`), a dane „historyczne” i „nadchodzące” zależą od `Clock`. Test ustawiający zegar po starcie nie zmieni seedu, więc test powinien wstawiać własne rezerwacje (np. przez `Dapper` na bazie fabryki) i nie liczyć na seed. Seed dla sali 6 (Bzura) jest nieaktywny, więc nie pojawia się na liście.
5. **Test fabryki:** `ApiFactory.Clock` to `FakeTimeProvider`. Plan mówi „ustaw przez `Clock.AdjustTime`”. `FakeTimeProvider` ma `SetUtcNow` i `Advance`. Nazwa `AdjustTime` nie występuje w repo (`grep`). Użyj `SetUtcNow`.
6. **Nagłówek `X-User-Id`:** `GET /rooms` nie ma `[Authorize]`, ale testy dodają `X-User-Id` (wzorzec z `HttpSmokeTests`). Zachowaj ten wzorzec.
7. **Nazwa pola JSON:** rekordy używają `snake_case` w nazwach właściwości (`office_id`, `hourly_rate_minor`), więc parametr `int weekly_booking_count` da pole `weekly_booking_count` bez dodatkowej konfiguracji.
8. **`../rezerwo-e2e/tests/api-rooms.spec.ts` istnieje** i dotyczy `/rooms`. Sprawdzić, czy nie porównuje całego obiektu sali (nowe pole mogłoby zepsuć dokładne porównanie).
9. Brak migracji: licznik jest wyliczany w zapytaniu, nie trzeba zmieniać schematu (`api/db/migrations`). Indeks `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` obsłuży filtr po `room_id` + `starts_at_utc`.

## Zakres

Bez zmian względem oryginału: `GET /rooms` zwraca dla każdej aktywnej sali `weekly_booking_count` (int, zero gdy brak rezerwacji). Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak dotąd. Trasy administracyjne, `availability`, UI, wykresy i eksporty bez zmian.

## Reguła tygodnia (OpenWiki, `week-policy.md`, sekcja `finance-week`)

- Początek: poniedziałek 06:00 czasu lokalnego biura, włącznie.
- Koniec: następny poniedziałek 06:00 czasu lokalnego, wyłącznie.
- Strefa każdego biura osobno; liczone są rezerwacje `status='confirmed'` według `starts_at_utc`.

### Granice tygodnia (algorytm)

1. `now = time.GetUtcNow()`; `local = TimeZoneInfo.ConvertTime(now, zone)`.
2. `daysSinceMonday = ((int)local.DayOfWeek + 6) % 7`.
3. `candidate = local.Date.AddDays(-daysSinceMonday).AddHours(6)` (`DateTimeKind.Unspecified`).
4. Jeśli `candidate > local.DateTime`, odejmij 7 dni (poniedziałek przed 06:00 należy do poprzedniego tygodnia).
5. `endLocal = candidate.AddDays(7)` (czas lokalny, nie `+168 h`).
6. `startUtc = TimeZoneInfo.ConvertTimeToUtc(candidate, zone)`, `endUtc = TimeZoneInfo.ConvertTimeToUtc(endLocal, zone)`.
7. Uwaga na zmianę czasu: 06:00 nie wpada w lukę ani w nakładkę w strefach Warszawy i Lizbony (zmiany o 01:00/02:00 UTC w niedzielę), więc `ConvertTimeToUtc` nie rzuci wyjątku. Mimo to pokryj test przejścia DST.

## Kroki implementacji (poprawione)

1. `RoomsController`: zmień konstruktor na `RoomsController(Db db, TimeProvider time)`.
2. `RoomRow`: dodaj pole `string time_zone`. Zapytanie: `SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,r.is_active,o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1`.
3. Dodaj pomocniczą metodę granic (nowy plik w `Rooms/`, np. `FinanceWeekWindow.ForOffice(DateTimeOffset now, TimeZoneInfo zone)`), zgodnie z algorytmem wyżej. Nie używaj `FinanceWeek` z DLL i nie zmieniaj `OccupancyWindow`.
4. Liczniki: jedno zapytanie zbiorcze zamiast N+1, np. dla każdego biura osobno (`DISTINCT time_zone`/`office_id`):
   `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN @ids GROUP BY room_id`
   Brak wiersza = 0 (`GetValueOrDefault`). Zapytanie uruchom po jednym razie na biuro (granice zależą od strefy).
5. Filtr `equipment` zostaje w pamięci jak dziś. Liczniki można liczyć dla sal po filtrze lub przed nim, wynik ten sam.
6. `RoomModels.cs`: dodaj `int weekly_booking_count` na końcu `Room`. Zaktualizuj jedyne wywołanie `new Room(...)` w `List`.
7. Testy: nowy `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (NUnit, wzorzec z `HttpSmokeTests`).
8. Sprawdź `../rezerwo-e2e/tests/api-rooms.spec.ts` pod kątem dokładnych porównań obiektów sali.
9. Uruchom `./check.sh api` (jeśli jest SDK; lokalnie `dotnet 10.0.404`).

## Kryteria akceptacji (testy)

- `ApiFactory` + `Clock.SetUtcNow(...)` (nie `AdjustTime`), własne dane przez SQLite fabryki, test na JSON (`JsonElement`), bez nowego typu odpowiedzi.
- Warszawa (UTC+1 w grudniu) i Lizbona (UTC+0): ten sam moment UTC daje inne granice. Dla `2026-12-14` poniedziałek: WAW start `05:00Z`, LIS start `06:00Z`.
- Rezerwacja dokładnie na starcie tygodnia: liczona; dokładnie na końcu (następny poniedziałek 06:00 lokalnie): nieliczona; 1 s przed końcem: liczona; 1 s przed startem: nieliczona.
- Rezerwacja zaczęta przed tygodniem, nachodząca na niego: nieliczona.
- `status='cancelled'`: nieliczona. Sala bez rezerwacji: obecna z `0`. Sala nieaktywna: nadal poza listą.
- Poniedziałek przed 06:00 lokalnie należy do poprzedniego tygodnia (zegar np. `05:59` lokalnie).
- `officeId` i `equipment` (`TABLICA` vs `tablica`) nadal działają.
- Pozostałe trasy (`/rooms/{id}/availability`, `admin/rooms`) bez nowego pola.
- Dokładne identyfikatory sal i ich liczniki.

## Otwarte ryzyka / niezweryfikowane

- Wnętrze `Rezerwo.Finance.Weeks.dll` nie było dekompilowane (brak narzędzia, bez LSP); ocena `FinanceWeek` opiera się na `strings` z DLL i na użyciu w `Availability`.
- Nie uruchamiano `./check.sh` ani testów.
- `OccupancyWindow` jest nieużywana poza testem. Czy to martwy kod, czy przygotowanie pod przyszłą funkcję, wymaga pytania do zespołu. Nie rozstrzygać z historii Git.
