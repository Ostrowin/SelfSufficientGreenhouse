# Uruchamianie i debug edge na Raspberry Pi

Krótki, praktyczny przewodnik: jak postawić `greenhouse-edge` na Raspberry Pi 4
i jak go zdebugować krok po kroku. Keep it simple.

> **Stan na teraz:** edge działa w trybie **symulacji** (`SimMoistureSensor`,
> `SimValve`). Prawdziwe czujniki/zawory (`GpioMoistureSensor`, `GpioValve`)
> to kolejny slice — patrz `../ToDo.md` (Faza 1). Czyli na Pi uruchamiasz na
> razie tę samą symulację co na laptopie, tyle że na docelowym sprzęcie.

---

## Co to jest edge (w 3 zdaniach)

Edge to „krawędź" z DEC-004: to on czyta czujniki, steruje zaworem, trzyma pętlę
sterowania i **Strażnika Bezpieczeństwa**. Ma działać dalej, nawet gdy serwer
lub sieć padną. Wszystko, co robi, zapisuje jako append-only log zdarzeń
(Cyfrowy Bliźniak) w SQLite, i opcjonalnie publikuje do serwera .NET.

## Mapa plików

```
greenhouse-edge/
  config.json            progi nawadniania, limity bezpieczeństwa, długość tiku, adres serwera
  run.py                 punkt wejścia — spina wszystko i uruchamia symulację
  report.py              czyta Bliźniaka i drukuje raport dzienny
  greenhouse/
    devices/
      sensor.py          interfejs Sensor + SimMoistureSensor      (Device Gateway, odczyt)
      actuator.py        interfejs Actuator + SimValve             (Device Gateway, sterowanie)
    sim/
      soil_model.py      prosta fizyka wilgotności gleby (środowisko testowe)
    control/
      rule.py            reguła progowa nawadniania (histereza)
      safety.py          Strażnik — niezależne blokady bezpieczeństwa
      loop.py            jeden tik: read → decide → safety → act → log
    twin/
      events.py          schemat zdarzeń Bliźniaka
      event_log.py       magazyn SQLite (append-only) + watermark publikacji
    sync/
      transport.py       interfejs Transport + RestTransport (HTTP)
      publisher.py       TwinPublisher — wysyłka zdarzeń do serwera (outbox)
  tests/                 test_safety.py, test_publisher.py
```

Zasada: logika siedzi za interfejsami `Sensor`/`Actuator`. Przejście na prawdziwy
sprzęt = napisanie `GpioMoistureSensor` i `GpioValve` — reszta bez zmian.

---

## Uruchomienie na Raspberry Pi

### 1. Wymagania

Raspberry Pi OS Bookworm ma Python 3.11 w komplecie. Sprawdź:

```bash
python3 --version        # oczekiwane: 3.11+
```

Zależności zewnętrzne: **żadne** (sama biblioteka standardowa). Nie potrzeba
`pip install` ani venva.

### 2. Pobierz kod na Pi

```bash
git clone https://github.com/Ostrowin/SelfSufficientGreenhouse.git
cd SelfSufficientGreenhouse/greenhouse-edge
```

### 3. Odpal symulację (offline, tylko lokalny Bliźniak)

```bash
python3 run.py                       # normalny przebieg 7 dni
python3 run.py --scenario stuck-valve   # wstrzyknięta usterka zaworu (test Strażnika)
```

Zobaczysz podsumowanie i plik `twin.db` z zapisanymi zdarzeniami.

### 4. Publikacja do serwera (opcjonalnie)

Podaj IP maszyny z serwerem .NET (nie `localhost` — patrz debug niżej):

```bash
python3 run.py --publish --server-url http://192.168.1.50:5080/api/telemetry/events
```

---

## Debug krok po kroku

Idź od najprostszego. Każdy krok albo potwierdza, że działa, albo wskazuje problem.

### Krok 1 — czy Python w ogóle rusza

```bash
python3 --version
python3 -c "import sqlite3; print('sqlite ok')"
```

Brak `python3` → `sudo apt install python3`. To wszystko, czego trzeba.

### Krok 2 — czy logika jest zdrowa (testy)

```bash
python3 -m unittest discover -s tests -v
```

Wszystko `ok` → pętla, Strażnik i publisher działają. Jakiś test czerwony →
masz dokładne miejsce błędu, zanim odpalisz cokolwiek na sprzęcie.

### Krok 3 — czy symulacja się kręci

```bash
python3 run.py
```

Patrz na podsumowanie: `Watering sessions` > 0 i `Safety events` = 0 przy
scenariuszu `normal`. Jeśli run się wywala — czytaj stack trace, to czysty
Python, błąd wskaże plik i linię.

### Krok 4 — zajrzyj do Bliźniaka (co się realnie zapisało)

```bash
sqlite3 twin.db "SELECT type, COUNT(*) FROM events GROUP BY type;"
sqlite3 twin.db "SELECT ts, payload FROM events WHERE type='safety_event';"
python3 report.py --db twin.db          # ładniejszy raport dzienny
```

Brak `sqlite3` (CLI) → `sudo apt install sqlite3` (do samego uruchomienia edge
nie jest potrzebny, tylko do ręcznego podglądu).

### Krok 5 — publikacja do serwera nie działa

Diagnozuj od dołu:

```bash
# a) czy serwer w ogóle odpowiada spod Pi?
curl http://192.168.1.50:5080/health          # oczekiwane: {"status":"ok"}

# b) jeśli curl wisi/odmawia:
#    - zły IP? sprawdź `hostname -I` na maszynie serwera
#    - firewall blokuje port 5080?
#    - serwer nasłuchuje tylko na localhost? uruchom go z --urls http://0.0.0.0:5080

# c) po udanej publikacji sprawdź po stronie serwera:
curl "http://192.168.1.50:5080/api/cultivations/cult-001/summary"
```

**Uwaga o `localhost`:** na wielu systemach `localhost` rozwiązuje się najpierw na
IPv6 (`::1`). Gdy serwer jest niedostępny, próba połączenia czeka na pełny
timeout zamiast szybko odmówić. Zawsze podawaj **konkretny IP** (`192.168.x.x`)
albo `127.0.0.1`, nie `localhost`.

**Ważne (DEC-004):** nawet gdy publikacja pada, edge **działa dalej** i buforuje
zdarzenia lokalnie (wzorzec outbox — watermark stoi i ponawia). W podsumowaniu
zobaczysz `Published to server: X sent, Y buffered`. `buffered > 0` = serwer był
nieosiągalny, dane czekają i pójdą przy następnym udanym połączeniu.

### Krok 6 — częste problemy

| Objaw | Przyczyna / co zrobić |
|---|---|
| `ModuleNotFoundError: greenhouse` | uruchamiasz z złego katalogu — musisz być w `greenhouse-edge/` |
| `python: command not found` | użyj `python3` (nie `python`) na Raspberry Pi OS |
| publikacja wisi kilka sekund | `localhost`/IPv6 timeout — podaj IP albo `127.0.0.1` |
| `Published: 0 sent, N buffered` | serwer nieosiągalny — sprawdź Krok 5; dane nie są tracone |
| run kończy się natychmiast | mała `run_days`/`tick_seconds` w `config.json` |

---

## Gdy dojdzie prawdziwy sprzęt (następny slice)

Nic z powyższego się nie zmienia. Dokładasz tylko implementacje sterowników za
istniejącymi interfejsami (`GpioMoistureSensor`, `GpioValve`) i podmieniasz `Sim*`
na nie w `run.py`. Symulator zostaje jako stałe środowisko testowe. Szczegóły i
lista zadań: `../ToDo.md` → Faza 1.
