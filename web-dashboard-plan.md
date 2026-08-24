# SSGreenhouse — Plan dashboardu webowego (Blazor / PWA)

Version: 0.1

> **Co to jest.** Przewodnik krok-po-kroku + lista TODO dla dashboardu webowego,
> który piszesz Ty. Zawiera modele danych i API, które **już istnieją** na
> serwerze .NET, realia integracji, plan fazowy i pomysły funkcji dla użytkownika.
> Zero kodu — sam plan. Źródła prawdy: [`architecture.md`](architecture.md),
> [`project.md`](project.md), [`roadmap.md`](roadmap.md),
> [`docs/twin-schema.md`](docs/twin-schema.md).
>
> **Dlaczego web, nie natywny MAUI (skrót).** UI w tym projekcie to głównie
> monitoring + raporty + sporadyczna decyzja (automatyzacja > zdalne sterowanie).
> Dziś i tak jest read-only (brak endpointu komend — §6.1). Web reużywa cały
> stack .NET, jeden deploy, działa na telefonie i desktopie, iteruje się
> błyskawicznie. Jedyny mocny argument za natywnym — push „w kieszeni" — łapiemy
> przez **PWA + Web Push**, a gdyby to nie wystarczyło, te same komponenty Blazor
> pakujemy później w **MAUI Blazor Hybrid** bez przepisywania (patrz §8, Faza W7).

---

## 1. Gdzie dashboard pasuje w systemie

Z [`architecture.md`](architecture.md): to **User Interaction Layer** — „okno i
sterownica człowieka". Nie dotyka sprzętu ani odruchów.

```
  Dashboard web ──REST──►  Serwer .NET (pamięć/mózg)  ◄──MQTT/REST──  Edge (Raspberry Pi)
  (User Interaction)       Digital Twin + API                         pętla + Safety Guardian
```

**Twarde zasady, których dashboard nie łamie (DEC-004):**
- Aplikacja **czyta** z serwera i (docelowo) wysyła cele/decyzje wysokiego poziomu.
- Aplikacja **nigdy** nie jest w pętli sterowania. Krawędź działa, nawet gdy
  przeglądarka i serwer są offline. Brak sieci = brak sterowania z weba, ale
  szklarnia dalej żyje.
- Złota Zasada ([`project.md`](project.md)): każdy ekran ma zmniejszać pracę
  użytkownika, nie dawać „więcej pilotów".

---

## 2. Decyzja techniczna: model hostingu Blazor

To pierwsza realna decyzja — ma duże konsekwencje. Skrót:

| Opcja | Plusy | Minusy | Kiedy |
|---|---|---|---|
| **Blazor Server** | najprościej; stan po stronie serwera; **SignalR daje live-update UI za darmo** (świetne dla dashboardu na żywo); ten sam proces co API | wymaga stałego połączenia (na LAN nie problem); słabsze jako offline/PWA | dashboard live w sieci szklarni |
| **Blazor WASM** | działa w przeglądarce, offline, **instalowalny jako PWA + Web Push**; hostowany przez ten sam ASP.NET = brak CORS | odczyt przez REST; większy start; brak „darmowego" realtime | „w kieszeni", offline, powiadomienia |
| **Blazor Web App (.NET 8+)** | jeden projekt, render-mode per komponent (Server/WASM/Auto) | trochę więcej koncepcji na start | gdy chcesz jedno i drugie |

**Rekomendacja:** serwer jest na `net10.0`, więc naturalny jest szablon
**Blazor Web App** z trybami renderowania. Start: **Server** (najszybciej do
żywego dashboardu, SignalR jako realtime bez dobudowywania push), a komponenty,
które mają działać offline/w kieszeni, przełącz na **WASM + PWA** w Fazie W6.
Wszystko hostowane w **tym samym** projekcie ASP.NET co API → jeden deploy, brak CORS.

---

## 3. Realia integracji (przeczytaj przed kodowaniem)

| Temat | Stan faktyczny | Konsekwencja dla dashboardu |
|---|---|---|
| Hosting | Serwer to ASP.NET; ma nawet HTML na `/` (Swagger UI, tylko Development) | Najprościej: dashboard **w tym samym projekcie** co API → same-origin, brak CORS, jeden deploy. |
| Base URL (dev) | `http://localhost:5192` / `https://localhost:7193` (launchSettings) | Same-origin → ścieżki względne (`/api/...`). Jeśli osobny host — dojdzie CORS + konfigurowalny URL. |
| Port 5080 | Edge zakłada `5080` w `config.json`, serwer domyślnie `5192` | Ujednolić (uruchamiać serwer z `--urls` albo wspólny port). Dotyczy edge↔serwer, nie samego dashboardu, jeśli współhostowany. |
| Auth | **Brak** — API całkowicie otwarte | Zaplanuj miejsce na login/token od początku (nawet jeśli v1 bez auth w LAN). Web publicznie wystawiony **musi** mieć auth. |
| Format JSON | Wire DTO **camelCase** (`cultivationId`), payload zagnieżdżony (nie string) | Deserializacja wprost do rekordów; patrz [`docs/twin-schema.md`](docs/twin-schema.md). |
| OpenAPI | `/openapi/v1.json` + Swagger UI na `/` (Development) | Rozeznanie kontraktu / generacja klienta. |
| Realtime | **Brak** po stronie API (brak SignalR/WebSocket/push w API) | Blazor Server ma własny SignalR do UI → live-update bez zmian w API (polling po stronie serwera). WASM/PWA: polling lub Web Push (wymaga wsparcia serwera). |
| Baza | SQLite, `EnsureCreated()` (bez migracji), seed w Development | Dane demo w dev; nie licz na trwałość schematu do czasu migracji EF. |

---

## 4. Modele danych serwera (encje — `Domain/`)

To jest to, co serwer przechowuje. Odwzoruj jako modele/DTO (read-only tam, gdzie
dashboard tylko czyta). Jeśli współhostujesz — reużyjesz istniejące rekordy DTO
wprost, bez duplikacji.

### `TwinEvent` — atom Cyfrowego Bliźniaka (append-only)
| Pole | Typ | Uwaga |
|---|---|---|
| `Id` | long | klucz, rosnący |
| `Ts` | string (ISO-8601) | czas zdarzenia (może być symulowany) |
| `CultivationId` | string | do której uprawy należy |
| `Type` | string | `reading` \| `decision` \| `command` \| `command_result` \| `safety_event` \| `cultivation_started` |
| `Payload` | string (JSON) | kształt zależny od `Type` — patrz [`docs/twin-schema.md`](docs/twin-schema.md) |
| `ReceivedAtUtc` | DateTimeOffset | czas przyjęcia przez serwer (≠ `Ts`) |

### `CropProfile` — receptura uprawy (wersjonowana)
Klucz złożony: (`Id`, `Version`). Strategie trzymane jako JSON.
| Pole | Typ | Uwaga |
|---|---|---|
| `Id` | string | np. `tomato-max-yield-v1` |
| `Name` | string | np. „Tomato — Maximum Yield" |
| `Crop` | string | `tomato` \| `lettuce` \| `basil`… |
| `OptimizationGoal` | string | `yield` \| `flavor` \| `water_efficiency` \| `energy_efficiency` \| `organic` |
| `Version` | int | auto-inkrement przy update |
| `CreatedBy` / `UpdatedBy` | string | autor |
| `CreatedAtUtc` / `UpdatedAtUtc` | DateTimeOffset | |
| `EnvironmentalTargetsJson` | JSON | zakresy temp/wilgotności/CO₂ |
| `IrrigationStrategyJson` | JSON | częstotliwość, objętość, strefy |
| `NutritionStrategyJson` | JSON | EC, pH, proporcje |
| `LightingStrategyJson` | JSON | spektrum, czas, intensywność |
| `GrowthStagesJson` | JSON (lista) | etapy wzrostu z nadpisaniami |
| `Notes` | string? | |
| `IsActive` | bool | soft-delete/dezaktywacja |
| `ReplacedByProfileId` | string? | link do nowszej wersji |

### `SensorMetadata` — rejestr czujników
| Pole | Typ | Uwaga |
|---|---|---|
| `SensorId` | string | klucz, np. `moisture-zone-3` |
| `Name` | string | np. „Main Climate Temp Probe" |
| `SensorType` | string | `temperature` \| `humidity` \| `moisture` \| `ph` \| `ec` \| `light_intensity` \| `co2` \| `flow_rate` |
| `Model` | string? | np. `XY-MD02` (RS485, DEC-008) |
| `MinRange` / `MaxRange` | double | zakres poprawnych odczytów |
| `Unit` | string? | `°C`, `%RH`, `µS/cm`… |
| `LocationCultivationId` | string? | przypisanie do uprawy |
| `LastCalibratedUtc` | DateTimeOffset? | |
| `IsHealthy` | bool | online/zdrowy? |
| `LastReadingUtc` | DateTimeOffset? | do wykrycia „stale" |
| `Notes` | string? | |

### `SafetyRule` — twarda blokada Strażnika
| Pole | Typ | Uwaga |
|---|---|---|
| `RuleId` | string | np. `no-dry-run-pump` |
| `Name` | string | |
| `RuleType` | string | `hard_bound` \| `soft_alert` \| `interlock` \| `timeout` |
| `Domain` | string | `climate` \| `irrigation` \| `nutrient` \| `energy` \| `system` |
| `Description` | string | co blokuje/wymusza |
| `ConditionsJson` | JSON | parametry warunku |
| `ViolationAction` | string | `veto` \| `warn` \| `throttle` \| `shutdown` |
| `Severity` | string | `critical` \| `high` \| `medium` \| `low` |
| `IsActive` | bool | |

---

## 5. DTO odpowiedzi (to, co realnie zwraca API)

Kształty do renderu w dashboardzie (nazwy pól na drucie: camelCase).

- **`CultivationSummary`** — `cultivationId`, `totalEvents`, `countsByType` (mapa typ→liczba), `latestMoisture`, `latestMoistureAt`, `safetyEvents`, `lastSafetyReason`.
- **`EventView`** — `id`, `ts`, `cultivationId`, `type`, `payload` (obiekt JSON).
- **`ProfileSummary`** — `id`, `name`, `crop`, `optimizationGoal`, `version`, `isActive`, `createdAtUtc`, `updatedBy`, `updatedAtUtc`. *(uwaga: summary nie zwraca samych strategii JSON — do szczegółów potrzebny osobny odczyt/rozszerzenie).* 
- **`SensorSummary`** — `sensorId`, `name`, `sensorType`, `model`, `minRange`, `maxRange`, `unit`, `locationCultivationId`, `lastCalibratedUtc`, `isHealthy`, `lastReadingUtc`, `registeredAtUtc`.
- **`SystemHealth`** — `status`, `timestamp`, `database{connected,totalEvents,lastEventTimestamp,lastEventReceivedUtc}`, `sensors{registered,healthy,unhealthy,stale}`, `profiles{active}`, `safety{activeRules}`.
- **`IngestResultWithVerdicts`** — `accepted`, `vetoed`, `errors[]` *(dotyczy edge→serwer; dashboard raczej nie ingeruje)*.
- **Błędy** — ustandaryzowane `ApiError` / `ValidationErrorResponse` (patrz `Contracts/Errors.cs`); dashboard powinien umieć je sparsować i pokazać sensowny komunikat.

---

## 6. Mapa API (pełna, dzisiejszy stan)

Base: `{serverUrl}` (albo względne `/api/...` przy współhostingu). Wszystko REST/JSON.

### Zdrowie / status
| Metoda | Ścieżka | Do czego w dashboardzie |
|---|---|---|
| GET | `/health` | szybki ping (jest serwer?) |
| GET | `/api/health` | j.w. z timestampem |
| GET | `/api/health/status` | dashboard: liczba zdarzeń, czujników, ostatni ingest (`lastEventReceivedUtc` = „kiedy edge się odezwał") |
| GET | `/api/health/sensors` | agregat zdrowia czujników |
| GET | `/api/health/events` | statystyki zdarzeń + 10 ostatnich |

### Uprawy (read side Bliźniaka)
| Metoda | Ścieżka | Query | Do czego |
|---|---|---|---|
| GET | `/api/cultivations/{id}/summary` | — | kafelek „stan uprawy na skróty" |
| GET | `/api/cultivations/{id}/events` | `type`, `limit` (1–1000, newest-first) | historia / feed zdarzeń, filtr po typie |

### Profile uprawy
| Metoda | Ścieżka | Do czego |
|---|---|---|
| POST | `/api/profiles` | utwórz profil |
| GET | `/api/profiles/{id}` | aktywna wersja profilu |
| GET | `/api/profiles/{id}/versions` | historia wersji |
| GET | `/api/profiles/{id}/v/{version}` | konkretna wersja |
| PUT | `/api/profiles/{id}` | update (tworzy nową wersję) |
| GET | `/api/profiles/crop/{crop}` | lista profili dla rośliny (`?goal=` filtr) |
| DELETE | `/api/profiles/{id}` | dezaktywacja (soft-delete) |

### Czujniki (rejestr + zdrowie)
| Metoda | Ścieżka | Do czego |
|---|---|---|
| POST | `/api/sensors/{id}/register` | rejestracja czujnika |
| POST | `/api/sensors/batch-register` | rejestracja wielu |
| GET | `/api/sensors/{id}` | szczegóły czujnika |
| GET | `/api/sensors/cultivation/{cultivationId}` | czujniki w uprawie |
| GET | `/api/sensors/type/{type}` | czujniki danego typu |
| GET | `/api/sensors/stale` | `?staleAfterSeconds=` (dom. 300) — offline/martwe |
| GET | `/api/sensors/cultivation/{cultivationId}/unhealthy` | niesprawne w uprawie |
| POST | `/api/sensors/{id}/assign` | przypisz do uprawy |
| PUT | `/api/sensors/{id}/calibration` | zapis kalibracji |
| PUT | `/api/sensors/{id}/health` | ustaw status zdrowia |

### Bezpieczeństwo (reguły Strażnika)
| Metoda | Ścieżka | Query | Do czego |
|---|---|---|---|
| GET | `/api/safety/rules` | `includeInactive` (dom. false) | lista reguł Strażnika, sort po severity — widok Alerty (W5) |

### Telemetria (edge → serwer; do wglądu, nie dla dashboardu)
| Metoda | Ścieżka | Uwaga |
|---|---|---|
| POST | `/api/telemetry/events` | ingest batcha z krawędzi; komendy walidowane przez Safety Guardian |

---

## 7. Luki serwera istotne dla dashboardu (planuj wokół nich)

Te rzeczy **nie istnieją** — albo obejdź je w v1, albo dopisz na serwerze zanim
zbudujesz zależny ekran. Warte zgłoszenia jako zadania serwerowe:

1. **Brak endpointu komend „w dół" (serwer → edge).** Serwer waliduje komendy
   przychodzące, ale nie ma API, którym dashboard wysyła polecenie/cel do krawędzi.
   → Zdalne sterowanie i „ustaw cel" wymagają nowego endpointu + ścieżki do edge
   (REST best-effort wg DEC-004). Do czasu tego — dashboard jest **read-only**.
2. **`TimeSeriesQueryService` istnieje, ale nie jest wystawiony.** Gotowe
   agregacje czasowe (bucket/avg/min/max) bez endpointu HTTP. → Albo dopisać
   `GET /api/cultivations/{id}/series`, albo agregować po stronie serwera/klienta z `/events`.
3. **`LatestMoisture` w summary bierze ostatni *dowolny* odczyt.** Po dojściu
   czujnika RS485 (wiele metryk) „latest reading" może nie być wilgotnością.
   → Do poprawy na serwerze (filtr po `payload.sensor`); dashboard nie powinien ślepo ufać temu polu.
4. **Brak dedykowanego statusu łączności urządzenia.** Najbliżej: `lastEventReceivedUtc`
   z `/api/health/status`. → Wystarczy na „online/offline + jak dawno".
5. **Brak auth i push (Web Push).** → v1: LAN bez auth albo prosty login; realtime
   na Blazor Server przez SignalR; Web Push (PWA) wymaga wsparcia serwera.
6. **Szczegóły profilu (strategie JSON) nie są w `ProfileSummary`.** → Do widoku
   szczegółów profilu potrzebne rozszerzenie DTO albo osobny odczyt pełnej encji.

---

## 8. Plan krok-po-kroku (fazowy)

Fazy dashboardu (W0–W7) zsynchronizowane z dojrzałością serwera. **W1–W4 da się
zrobić już dziś** (read-only). W6 (offline/push) i W7 (natywna powłoka) to opcje
na później.

### Faza W0 — Szkielet i połączenie
Cel: dashboard startuje, łączy się z serwerem, pokazuje „online/offline".
1. Dodaj projekt/host Blazor (rekomendacja: **Blazor Web App** współhostowany w projekcie serwera → same-origin, brak CORS).
2. DI: typowany `HttpClient` / bezpośrednie serwisy do odczytu API; opcjonalny konfigurowalny base URL (jeśli osobny host).
3. Layout + nawigacja (menu boczne/taby), motyw jasny/ciemny, responsywność (telefon + desktop).
4. Wywołanie `/api/health/status`; wskaźnik połączenia + `lastEventReceivedUtc`.
5. Jednolita obsługa błędów `ApiError` + stan „brak połączenia".

### Faza W1 — Dashboard (read-only)
Cel: „jednym rzutem oka wiem, że szklarnia żyje".
1. Strona **Dashboard**: karty z `/api/health/status` (zdarzenia, czujniki zdrowe/stale, aktywne reguły).
2. Karta uprawy z `/api/cultivations/{id}/summary` (wilgotność, ostatni safety reason, liczniki).
3. Odświeżanie: Blazor Server → auto-refresh przez timer/SignalR; przycisk „odśwież".
4. Stan „edge offline" gdy `lastEventReceivedUtc` stary.

### Faza W2 — Uprawa / Cyfrowy Bliźniak (historia + wykresy)
Cel: oś czasu i trend wilgotności.
1. Strona **Uprawa**: feed z `/api/cultivations/{id}/events` (filtr `type`, paginacja przez `limit`).
2. Renderowanie payloadów per typ zdarzenia (reading/decision/command/safety_event) — patrz [`docs/twin-schema.md`](docs/twin-schema.md).
3. Wykres wilgotności w czasie (biblioteka wykresów dla Blazor). **Decyzja:** albo
   agregacja z `/events`, albo (lepiej) poproś o endpoint time-series (§7.2).
4. Po RS485: wiele serii (temp/pH/EC/NPK) — selektor metryki (`payload.sensor`).

### Faza W3 — Profile uprawy
Cel: użytkownik wybiera recepturę, nie wpisuje progów.
1. Lista profili dla rośliny `/api/profiles/crop/{crop}` (+ filtr `goal`).
2. Szczegóły profilu `/api/profiles/{id}` (+ historia `/versions`, konkretna `/v/{version}`).
3. (Opcjonalnie) tworzenie/edycja profilu (POST/PUT) — uwaga na strategie JSON.
4. „Aktywny profil dla uprawy" — **wymaga** powiązania profil↔uprawa (dziś brak w API; zgłoś jako lukę).

### Faza W4 — Czujniki
Cel: „czy sprzęt działa i jest skalibrowany".
1. Lista czujników uprawy `/api/sensors/cultivation/{id}` + status zdrowia.
2. Szczegóły czujnika, ostatni odczyt, kalibracja (`lastCalibratedUtc`).
3. Widok „stale/unhealthy" (`/api/sensors/stale`, `/cultivation/{id}/unhealthy`).
4. (Opcjonalnie) akcje: przypisanie, zapis kalibracji, ustaw zdrowie.

### Faza W5 — Alerty i bezpieczeństwo
Cel: użytkownik widzi problem od razu po wejściu.
1. Widok **Alerty**: `safety_event` z feedu + `lastSafetyReason` z summary.
2. Lista aktywnych reguł bezpieczeństwa (gdy serwer wystawi `SafetyRule` przez API — dziś brak endpointu; zgłoś).
3. Wyróżnienie krytycznych zdarzeń w UI (kolor/severity).

### Faza W6 — PWA + powiadomienia (opcja „w kieszeni")
Cel: instalowalny dashboard + „system stuka w ramię".
1. Manifest PWA + service worker → instalacja na telefonie/desktopie, ikona, offline shell.
2. Cache ostatnich danych (dashboard pokazuje ostatni znany stan + znacznik „nieaktualne").
3. **Web Push** dla `safety_event` — **wymaga** wsparcia serwera (§7.5). To jest
   moment, w którym web dogania natywny „shoulder-tap".
4. Komponenty offline przełącz na render **WASM** (jeśli startowałeś od Server).

### Faza W7 — (Opcja) natywna powłoka MAUI Blazor Hybrid
Cel: natywny push/kamera/widżety **bez przepisywania**.
> Rozważ dopiero, gdy Web Push okaże się niewystarczający (np. natywne
> powiadomienia, kamera do „loguj zbiór + zdjęcie" z Fazy 4).
1. Opakuj **te same** komponenty Blazor w projekt MAUI Blazor Hybrid.
2. Dołóż natywne: push, kamera, widżety — reużywając logiki UI.

### Faza W-control — Sterowanie / cele (czeka na serwer)
Cel: dashboard wysyła cel/komendę wysokiego poziomu.
> **Blokada:** brak endpointu komend serwer→edge (§7.1) i DEC-004 (odruchy zostają na edge).
1. Poczekaj na `POST /api/cultivations/{id}/commands` (lub podobny) + ścieżkę do edge.
2. UI potwierdzeń: pokaż werdykt Safety Guardiana (`_verdict.allowed` + `reasons`).
3. Zawsze pokazuj „to jest prośba, edge ma ostatnie słowo" — zero iluzji pełnej kontroli.

### Cross-cutting (przez wszystkie fazy)
- Jednolita obsługa błędów `ApiError`/walidacji.
- Testy: logika komponentów (bUnit) + kontrakt klienta API (mock HTTP).
- Motyw jasny/ciemny, responsywność (mobile-first), lokalizacja PL/EN, dostępność.
- Auth (nawet prosty) zanim dashboard trafi poza LAN.

---

## 9. TODO (odhaczaj po QA)

### W0 — Szkielet
- [x] Projekt Blazor Web App współhostowany w serwerze (same-origin, Interactive Server; `/` = dashboard, `/swagger` = API docs; zweryfikowane, API 404 dalej JSON)
- [x] DI + klient odczytu API + konfigurowalny URL (typowany `GreenhouseApiClient` przez `HttpClient`, base URL z `Dashboard:ApiBaseUrl`; seam gotowy pod WASM — reużywa DTO serwera)
- [~] Layout + nawigacja + motyw + responsywność (topbar + nav + wskaźnik; topbar zawija się <640px, `conn-label` chowany na telefonie; motyw ciemny do zrobienia w cross-cutting)
- [x] Wskaźnik połączenia z `/api/health/status` (komponent `ConnectionStatus`, polling co 10 s: Online / Edge cichy / Offline; zweryfikowane — „Online" na seedzie)
- [x] Jednolita obsługa błędów + stan „brak połączenia" (`ApiResponse<T>`: sukces / błąd serwera z parsem `ApiError` / `NoConnection`). **Domknięte po audycie** — załatane trzy dziury: (1) `JsonException`/`NotSupportedException` na odpowiedzi 200 uciekał jako nieobsłużony wyjątek → 500 na prerenderze (to zabijało `/profile`); (2) awaria `/api/sensors/stale` malowała wszystkie czujniki na „OK" — teraz stan „brak danych" + baner; (3) wyjątek w pętli auto-odświeżania zabijał ją na stałe (dashboard zamarzał, wskaźnik dalej świecił „Online"). Zasada: **awaria nigdy nie udaje dobrej wiadomości.**

### W1 — Dashboard
- [x] Karty statusu systemu (`/api/health/status` → `StatCard`: zdarzenia, czujniki zdrowe/stale, profile, reguły; zweryfikowane na seedzie 66/3-3/1/1)
- [x] Karta uprawy (`/api/cultivations/{id}/summary`; uprawa z `Dashboard:DefaultCultivationId`, bo brak endpointu listy upraw — §7)
- [x] Auto-refresh (`PeriodicTimer` co 10 s, push przez SignalR w Interactive Server) + przycisk „Odśwież" + „zaktualizowano X temu"
- [x] Stan „edge offline" wg `lastEventReceivedUtc` (baner „Krawędź milczy od…" po 5 min ciszy; próg = domyślny stale czujnika)

### W2 — Twin / historia
- [x] Feed zdarzeń (`/uprawa`; `/events` z filtrem `type` i „Pokaż więcej" przez `limit` do 1000)
- [x] Renderery payloadów per typ zdarzenia (`EventRow`: sensor_reading/command/safety_event + fallback raw JSON; ikony + etykiety PL)
- [x] Wykres trendu — **decyzja: agregacja z `/events` po stronie klienta** (`Sparkline`, ręczny SVG, zero bibliotek; endpoint time-series §7.2 jako przyszłe ulepszenie, nota w UI)
- [x] Selektor metryki (generyczny po `payload.sensor` — dziś `air_temperature`/`air_humidity`/`co2`, gotowy na RS485 temp/pH/EC/NPK) — **naprawione 2026-07-11:** cały łańcuch seed/symulator/dashboard wyrównany do kontraktu `reading`+`payload.sensor` (rozjazd schematu z ToDo Faza 0); `EventRow` dodatkowo flaguje odczyty `[fault]`/`[stale]`

### W3 — Profile
- [x] Lista profili per roślina + filtr goal (`/profile`; `/api/profiles/crop/{crop}?goal=`, etykiety celów PL)
- [x] Szczegóły + historia wersji (master-detail: klik profilu → `/versions` jako tabela; strategie JSON pominięte — §7.6, nota w UI)
- [ ] (Opc.) tworzenie/edycja profilu — świadomie pominięte w v1 (read-only; edycja strategii JSON to osobny, większy temat)
- [x] Zgłoś lukę: powiązanie aktywny profil ↔ uprawa (dalej brak w API — §7; „aktywny profil dla uprawy" czeka na powiązanie serwerowe)
- **Naprawione po drodze (blokery serwera):** SQLite `ORDER BY DateTimeOffset` w `ListProfilesByCropAsync` (sort client-side); `ProfileSummary` miał 2 konstruktory → niedeserializowalny w kliencie, zamieniono konstruktor domenowy na fabrykę `FromDomain`.

### W4 — Czujniki
- [x] Lista czujników uprawy + zdrowie (`/czujniki`; `/api/sensors/cultivation/{id}`, kolor lewej krawędzi + badge OK/stale/niesprawny, precedencja: niesprawny > stale > OK)
- [x] Szczegóły + kalibracja (zakres+jednostka, ostatni odczyt „X temu", ostatnia kalibracja — inline w kafelku)
- [x] Widok stale/unhealthy (podsumowanie „N czujników · X stale · Y niesprawnych"; stale z `/api/sensors/stale?staleAfterSeconds=300` skrzyżowane z listą — cichy, ale „zdrowy" też złapany; zweryfikowane: seed pokazuje 3× stale)
- [ ] (Opc.) akcje: assign / kalibracja / health — świadomie pominięte w v1 (read-only, `keep it simple`)
- **Naprawione prewencyjnie:** `SensorSummary` miał 2 konstruktory (jak `ProfileSummary`) → niedeserializowalny w kliencie; konstruktor domenowy zamieniony na fabrykę `FromDomain` (7 wywołań).

### W5 — Alerty
- [x] Widok safety events + last safety reason (`/alerty`; feed `?type=safety_event` reużywa `EventRow`; uspokajający pusty stan gdy brak wetów)
- [x] Wyróżnienie krytycznych (severity/kolor: critical→czerwony, high→pomarańcz, medium→żółty, low→szary; badge + lewa krawędź)
- [x] **(Serwer) lista aktywnych reguł przez API — DOROBIONE:** nowy `GET /api/safety/rules` (`SafetyEndpoints.cs`, `SafetyRuleSummary` z `FromDomain`, sort po severity client-side); zweryfikowane na seedzie („Overheat Protection", critical)
- **Naprawione po drodze:** `safety_event` payload ma `reasons` (tablica) + `timestamp`, nie `reason` — `EventRow` czyta teraz `reasons` (join „; "), z fallbackiem na `reason`/raw. *(Uwaga: summary `lastSafetyReason` na serwerze też czyta `reason` — ta sama luka co §7.3, do zgłoszenia.)*

### W6 — PWA + push
- [x] Manifest + service worker (instalacja, offline shell) — „łatwa połówka": `manifest.webmanifest` (standalone, ikony 192/512 maskable), `service-worker.js` (network-first nawigacje → fallback `offline.html`, cache-first dla shell; celowo NIE cache'uje `_framework`), rejestracja w `App.razor`; zweryfikowane HTTP 200 + poprawne MIME
- [ ] Cache ostatnich danych + znacznik nieaktualności — wymaga WASM (żywe dane przez SignalR nie działają offline)
- [ ] (Serwer) Web Push + subskrypcja z klienta — „trudna połówka": klucze VAPID, magazyn subskrypcji, wysyłka (§7.5)
- [ ] Komponenty offline na render WASM (przełączenie z Interactive Server)

### W7 — (Opc.) MAUI Blazor Hybrid
- [ ] Opakowanie komponentów Blazor w powłokę MAUI
- [ ] Natywny push / kamera / widżety

### W-control — Sterowanie (po stronie serwera najpierw)
- [ ] (Serwer) endpoint komend serwer→edge + ścieżka do krawędzi
- [ ] UI wysyłki komendy + prezentacja werdyktu Guardiana
- [ ] Jasny komunikat „edge ma ostatnie słowo" (DEC-004)
- [ ] **Auth wchodzi tutaj** (DEC-007, §13) — komendy dostępne tylko dla zalogowanego użytkownika. To jest termin, w którym logowanie przestaje być kosmetyką.

### Cross-cutting
- [ ] **Auth — świadomie odłożony (DEC-007, patrz §13).** Zakres docelowy: proste logowanie (login + hasło, jedno konto, bez ról, bez ASP.NET Identity). Wpina się razem z **W-control**, nie wcześniej.
- [ ] Ingest z krawędzi (`POST /api/telemetry/events`) zostaje **otwarty** na etapie dev — do rewizji przy wyzwalaczach z §13
- [ ] (Przy auth) rozbicie `GreenhouseApiClient` na `IGreenhouseApi` + `DirectGreenhouseApi` — bez tego auto-odświeżanie dostanie 401 po starcie obwodu SignalR (§13)
- [ ] (Przy auth) strona logowania jako **statyczny SSR** — `SignInAsync` wymaga `HttpContext`, a `<Routes>` ma globalny `@rendermode="InteractiveServer"`
- [ ] (Przy auth) rozdzielić publiczny `/health` (liveness) od `/api/health/status` (wycieka liczbę zdarzeń/czujników/reguł)
- [x] Testy komponentów (bUnit) + kontraktu klienta API — projekt `greenhouse-server/tests/SSGreenhouse.Server.Tests` (xUnit + bUnit 2 + `WebApplicationFactory`), **53 testy, zielone**. Zakres: kontrakt klienta na realnych kształtach JSON, mapowanie błędów (404/502/offline/timeout), budowanie URL-i, renderery `EventRow` per typ zdarzenia, stany `ConnectionStatus`, `StatCard`, `Sparkline`, oraz test hosta (marker `@rendermode`, routing `/api/*` vs `/`). Każdy test regresyjny zweryfikowany **mutacją** — potwierdzone, że pada przy przywróceniu błędu.
- [x] **Lokalizacja PL/EN** — `IStringLocalizer` + `Resources/SharedResource.resx` (neutralny = PL) i `.en.resx`; `UseRequestLocalization` (ciasteczko → `Accept-Language` → PL); przełącznik PL/EN w topbarze przez endpoint `GET /culture/set` (statyczny, bo ciasteczko wymaga `HttpContext`; `LocalRedirect` blokuje open-redirect). `<html lang>` śledzi kulturę — **przy okazji naprawiony błąd a11y** (polska treść serwowana jako `lang="en"`). Zweryfikowane klikiem w obie strony + 12 testów (parzystość kluczy resx, zgodność placeholderów `{0}`, render satelity EN, endpoint kultury, `lang`).
- [x] Motyw ciemny/jasny (tokeny CSS + `prefers-color-scheme`)
- [ ] Audyt dostępności — odłożony świadomie. Znane usterki: wskaźnik połączenia na mobile komunikuje stan **samym kolorem** (`.conn-label` ukryty <720px); kontrast `--text-faint` niezmierzony; brak `role="alert"` na banerach i `aria-busy` na stanach ładowania.

---

## 10. Pomysły funkcji dla użytkownika (filtr: Złota Zasada)

Każdy pomysł oceniaj przez „*czy to zmniejsza pracę użytkownika?*". Pogrupowane
od najtańszych/najbliższych obecnemu API do wizjonerskich.

**Blisko (na dzisiejszym API, read-only):**
- **„Stan w 3 sekundy"** — jeden ekran startowy: zielono/żółto/czerwono dla uprawy, bez scrollowania.
- **Trend wilgotności** z prostą interpretacją słowną („schnie szybciej niż wczoraj").
- **Karta zdrowia sprzętu** — ile czujników online, co jest stale, kiedy ostatnia kalibracja.
- **Feed zdarzeń jak oś czasu** — czytelne ikony per typ (podlanie, decyzja, blokada).
- **Wykrywanie ciszy krawędzi** — „edge nie odzywał się 12 min" na podstawie `lastEventReceivedUtc`.
- **Widok desktop obok terminala** — duży ekran przy debugowaniu sprzętu na Pi (przewaga weba).

**Średnio (drobne rozszerzenia serwera):**
- **Powiadomienia o safety_event** (Web Push / SignalR) — użytkownik reaguje tylko gdy trzeba.
- **Wykresy wielometrykowe** po RS485: wilgotność, temperatura gleby, pH, EC, NPK — z pasmami „norma/uwaga".
- **Wybór profilu uprawy kreatorem** — „Pomidor → Max plon / Mniej wody" zamiast wpisywania progów.
- **Dziennik uprawy** — ręczne wpisy „posadziłem/zebrałem" + zdjęcia (ground truth do Fazy 4 uczenia).
- **Karta „co zrobić dziś"** — jedyna lista zadań fizycznych (dolej wody, uzupełnij nawóz).

**Wizja (wymaga Faz 4–6 + AI serwera):**
- **Rekomendacje z wyjaśnieniem** — „proponuję więcej wody, bo prognoza upału" + przycisk Zatwierdź.
- **Predykcja fali upałów** i pre-cooling (zgodnie z sekcją Climate Resilience w [`project.md`](project.md)).
- **Raport po zbiorze** — plon/jakość vs profil, sugestie ulepszeń receptury.
- **Tryb „aprobaty"** — dashboard pyta tylko o decyzje niepewne/konsekwentne, resztę robi system.
- **Wiele szklarni/upraw** w jednym widoku, gdy projekt urośnie.

---

## 11. Pierwszy krok, gdy usiądziesz do kodu

1. Uruchom serwer w Development, wejdź na Swagger UI (`/`) i `/openapi/v1.json` — zobacz kontrakt na żywo.
2. Zbuduj **W0** jako Blazor Web App **współhostowany** w projekcie serwera (same-origin, ścieżki `/api/...`, brak CORS).
3. Zrób **W1** na danych seed (dev). To da działający, wartościowy ekran zanim dotkniesz reszty.
4. Równolegle zgłoś do backlogu serwera luki z §7 — one odblokowują W2 (wykresy), W5/W6 (alerty/push) i sterowanie.

---

## 12. Kreator szklarni / mapa rządków (DEC-006)

Model przestrzenny: **Szklarnia (wymiary) → Rządek = Cultivation** (jedno warzywo,
własny profil, własny Bliźniak, własny czujnik). Szczegóły i uzasadnienie: DEC-006
w [`project.md`](project.md).

Jeden model, dwa widoki:
- **Kreator** (edycja) — dodajesz szklarnie i rządki, przypisujesz warzywo/profil + czujnik.
- **Mapa statusu** (read-only) — ten sam układ, rządki kolorowane wg stanu (OK/uwaga/alarm).

Kolejność (keep it simple): najpierw encja `Greenhouse` + metadane rządka i API na
serwerze (zmiana ontologii — ryzyko schematu z Fazy 0), potem **mapa statusu** na
istniejących danych, a bogaty edytor wizualny (wymiary/pozycje) dopiero na końcu.
Wymiary na razie jako opcjonalne metadane — nic ich jeszcze nie automatyzuje.

---

## 13. DEC-007 — Auth odłożony do W-control

**Decyzja.** Dashboard i ingest zostają **bez uwierzytelniania** na etapie developmentu.
Auth wchodzi jako **proste logowanie (login + hasło, jedno konto, bez ról)** dopiero
razem z **W-control** — czyli gdy dashboard zacznie wysyłać komendy do krawędzi.

**Dlaczego nie teraz.** Dopóki dashboard tylko *czyta*, logowanie chroni głównie
poufność liczby zdarzeń — znikoma wartość w LAN. Do Bliźniaka pisze dziś symulator
na localhoście: nie ma sprzętu, prawdziwych danych ani ekspozycji na zewnątrz. Klucz
API na ingest kosztowałby realnie (konfiguracja i rotacja na Pi, debugowanie 401),
a chroniłby przed zagrożeniem, którego nie ma. Rozważany wcześniej wariant
„najpierw zamknij ingest" został **odrzucony** jako przedwczesny.

**Dlaczego akurat W-control.** Odczyt i wydawanie poleceń to nie to samo uprawnienie.
W chwili, gdy UI może poruszyć zaworem, logowanie przestaje być kosmetyką i staje się
granicą bezpieczeństwa sterowania. To jest naturalny, nieprzesuwalny termin.

**Wyzwalacze, które unieważniają tę decyzję** (którykolwiek → auth staje się pilny):
1. Serwer wystawiony poza LAN (port-forward, tunel, reverse proxy) — wtedy **także HTTPS**.
2. Powstaje endpoint komend serwer→edge (§7.1) — czyli W-control.
3. Prawdziwy sprzęt zaczyna zasilać dane, na których uczy się Faza 4 — skażenie
   Bliźniaka fałszywymi zdarzeniami przestaje być teoretyczne.
4. W sieci pojawiają się urządzenia/osoby, których nie kontrolujesz.

**Dług techniczny do spłacenia razem z auth** (szczegóły w TODO §9, Cross-cutting):
- `GreenhouseApiClient` woła serwer **sam po HTTP**. Po nałożeniu ciasteczkowego auth
  prerender przejdzie (jest `HttpContext`), ale auto-odświeżanie po starcie obwodu
  SignalR dostanie **401** — strona ładuje się dobrze i psuje po 10 s. Lekarstwo:
  `IGreenhouseApi` + `DirectGreenhouseApi` (in-process) dla Interactive Server,
  `HttpGreenhouseApi` (bearer) dla przyszłego WASM.
- Strona logowania musi być **statycznym SSR** — `SignInAsync` potrzebuje `HttpContext`,
  a `<Routes>` ma globalny `@rendermode="InteractiveServer"`.
- ASP.NET Core Identity **odradzany** — ciągnie tabele i migracje, a projekt stoi
  na `EnsureCreated()`. Wystarczy `PasswordHasher<T>` + ciasteczko.
