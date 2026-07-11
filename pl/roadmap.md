# SSGreenhouse — Mapa drogowa autonomii

> ⚠️ Mirror PL może być nieaktualny — wiążąca jest wersja angielska w katalogu głównym (ostatnie zmiany: przegląd architektury 2026-07, patrz `ToDo.md`).

Wersja: 0.1

Zasada porządkująca: każda faza to **szczebel na drabinie autonomii**, a nie zbiór funkcji. Testem dla każdej fazy jest Złota Zasada z `project.md`: *czy to zmniejsza pracę wymaganą od użytkownika?* Obciążenie użytkownika powinno maleć monotonicznie od Fazy 0 do 6.

---

## Faza 0: Fundament

**Cel:** Zbudować szkielet danych i łączność urządzeń. Nic agronomicznego nie jest jeszcze zautomatyzowane — ta faza daje prawo do automatyzacji w kolejnych.

**Co system potrafi:**

- Modelować podstawową ontologię: szklarnia, uprawa, roślina, urządzenie, czujnik, aktuator, zdarzenie.
- Przyjmować i przechowywać odczyty czujników jako historię; pokazywać bieżący stan.
- Identyfikować/uwierzytelniać urządzenia i użytkowników.

**Co użytkownik nadal musi robić:** Wszystko, co agronomiczne i operacyjne — instalować i kalibrować sprzęt, decydować, planować i działać całkowicie ręcznie. System jest rejestrem danych, nie asystentem.

**Kluczowe ryzyka / niewiadome:**

- Błędny model danych na tym etapie to najdroższy błąd w całej mapie drogowej — Cyfrowy Bliźniak (Faza 4) jest tylko tak dobry, jak schemat ustalony teraz.
- Fragmentacja sprzętu/protokołów; niezawodność łączności.
- Zero widocznej wartości dla użytkownika → ryzyko adopcji/motywacji.

---

## Faza 1: Podstawowe sterowanie szklarnią

**Cel:** Przekształcić szklarnię w coś, czym można sterować i *ufać, że nie zaszkodzi uprawie*. Niezawodne wykonawstwo z gwarancjami bezpieczeństwa.

**Co system potrafi:**

- Wykonywać komendy na aktuatorach (zawory, wentylatory, oświetlenie, grzałka).
- Egzekwować twarde blokady bezpieczeństwa (brak pracy pompy na sucho, brak przegrzania).
- Potwierdzać skutek komendy przez telemetrię (zamknięta pętla, nie „wyślij i zapomnij").
- Uruchamiać proste harmonogramy czasowe.

**Co użytkownik nadal musi robić:** Decydować **co** zrobić i **kiedy**. To niezawodna ręka, nie mózg — użytkownik dostarcza całego osądu.

**Kluczowe ryzyka / niewiadome:**

- Bezpieczeństwo aktuatorów: zablokowany zawór zalewa uprawę bez nadzoru.
- Rozjazd stanu: komenda wysłana, gdy urządzenie jest offline; idempotencja komend.
- Zdefiniowane zachowanie awaryjne przy utracie łączności.

---

## Faza 2: Automatyzacja sterowana czujnikami

**Cel:** Zamknąć pętlę. Reagować na środowisko automatycznie względem celów. Pierwsza realna redukcja pracy użytkownika.

**Co system potrafi:**

- Utrzymywać wartości zadane przez sterowanie progowe/regułowe (wilgotność < X → nawodnij; temperatura > Y → wentyluj).
- Aktywne chłodzenie na równi z grzaniem: cieniowanie (rolety/siatki cieniujące) i wymuszona wentylacja jako obrona przed falą upałów.
- Alarmować przy warunkach poza zakresem i oznaczać podstawowe anomalie.
- Utrzymywać warunki w ramach **granic wyznaczonych przez użytkownika** — deterministycznie i w pełni wyjaśnialnie, bez uczenia się.

**Co użytkownik nadal musi robić:** Definiować cele i progi (nadal wymaga wiedzy agronomicznej), stroić reguły, reagować na alarmy, diagnozować przyczyny.

**Kluczowe ryzyka / niewiadome:**

- Dryf/awaria czujnika → pewne błędne decyzje (śmieci na wejściu). Potrzebne zdefiniowane „co robić, gdy czujnik padnie".
- Konflikt/oscylacja reguł (grzałka kontra wentylacja walczą ze sobą).
- Kruchość progów między etapami wzrostu; zmęczenie alarmami.

---

## Faza 3: System Profili Uprawy

**Cel:** Przenieść wiedzę z głowy użytkownika do wielokrotnego użytku przepisów. To skok „**wiedza > sprzęt**" — użytkownik przestaje potrzebować agronomii, by uzyskać dobre cele.

**Co system potrafi:**

- Stosować Profil Uprawy (cele środowiskowe, strategie nawadniania/odżywiania/oświetlenia, etapy wzrostu), który napędza pętlę sterowania z Fazy 2.
- Automatycznie zmieniać wartości zadane w miarę przechodzenia rośliny przez etapy wzrostu.
- Wersjonować i współdzielić profile; nieść zadeklarowany cel optymalizacji (plon / smak / woda).

**Co użytkownik nadal musi robić:** **Wybrać** profil i cel, a następnie sadzić, zbierać, uzupełniać i obsługiwać wyjątki. Użytkownik wybiera strategię zamiast autorować cele.

**Kluczowe ryzyka / niewiadome:**

- Pochodzenie i poprawność profilu — kto go stworzył i czy jest właściwy dla *tego* sprzętu i klimatu?
- Wykrywanie etapu wzrostu: czy system zna etap, czy nadal mówi mu o tym użytkownik?
- Łagodne obsłużenie rozbieżności profil-vs-rzeczywistość.

---

## Faza 4: Cyfrowy Bliźniak + optymalizacja

**Cel:** System pamięta i uczy się. Każda uprawa produkuje dane, które ulepszają kolejne — koło zamachowe danych zaczyna się kręcić.

**Co system potrafi:**

- Utrzymywać pełnego Cyfrowego Bliźniaka na uprawę: historia czujników, zdjęcia, zdarzenia, interwencje, wyniki zbiorów, predykcje.
- Korelować działania → wyniki; rekomendować ulepszenia profilu; prowadzić kontrolowane porównania między profilami.
- Ujawniać predykcje trajektorii. Uczenie jest tu **doradcze**, jeszcze nie autonomiczne.
- Przewidywać fale upałów (historia Bliźniaka + prognoza pogody) i *rekomendować* wyprzedzające nawadnianie dla chłodzenia ewaporacyjnego — zanim liście się spalą.

**Co użytkownik nadal musi robić:** Przeglądać rekomendacje i zatwierdzać zmiany profilu; rejestrować wyniki i jakość zbiorów (prawda źródłowa, która umożliwia uczenie); podejmować decyzje wysokiego poziomu. Rola przechodzi w **kuratora**.

**Kluczowe ryzyka / niewiadome:**

- Przyczynowość/atrybucja — czy zmiana dała lepszy plon, czy to była pogoda?
- Jakość danych: wyniki muszą być rejestrowane rzetelnie i spójnie.
- Problem małego N — mało upraw oznacza słabe uczenie; ryzyko przeuczenia jednej szklarni.
- Wymóg wyjaśnialności (nakazany w `project.md`) musi się utrzymać, gdy wchodzą modele.

---

## Faza 5: System pół-autonomicznych decyzji

**Cel:** System podejmuje i wyjaśnia decyzje wykraczające poza sztywne reguły. Użytkownik przechodzi z operatora w **zatwierdzającego** — autonomia nadzorowana.

**Co system potrafi:**

- Proponować i, w wyznaczonych granicach, wykonywać nietrywialne decyzje: zmiany strategii w trakcie uprawy, wykrywanie chorób/szkodników/niedoborów z obrazów, zmiana priorytetów celów optymalizacji, uprzedzanie przewidywanych problemów.
- Działać na progach pewności: wysoka pewność → działaj; niska pewność → zapytaj.
- Reagować autonomicznie na prognozy fal upałów: wstępnie schładzać przez wyprzedzające nawadnianie, cieniowanie i wymuszoną wentylację przed skokiem temperatury.
- Wyjaśniać „dlaczego" każdej decyzji.

**Co użytkownik nadal musi robić:** Zatwierdzać decyzje istotne lub o niskiej pewności, ustawiać cel i bariery bezpieczeństwa, obsługiwać wyjątki fizyczne. Przegląda raporty zamiast prowadzić.

**Kluczowe ryzyka / niewiadome:**

- Kalibracja zaufania — kiedy działać, a kiedy pytać; rzetelne szacowanie pewności.
- Odpowiedzialność za autonomiczne działanie, które uszkadza uprawę.
- Sytuacje spoza rozkładu, których system nigdy nie widział; nadpisanie przez człowieka musi zawsze istnieć.

---

## Faza 6: W pełni autonomiczna szklarnia

**Cel:** Wizja. System posiada uprawę od początku do końca względem wybranego celu.

**Co system potrafi:**

- Prowadzić pełny cykl uprawy autonomicznie; samodiagnozować i samokorygować.
- Zarządzać zasobami wody/energii/składników; nieustannie optymalizować między uprawami.
- Eskalować **wyłącznie** prawdziwe wyjątki (awaria sprzętu, potrzeba uzupełnienia, faktyczna decyzja człowieka).
- Generalizować między metodami uprawy (szklarnia, hydroponika, akwaponika, wertykalna).

**Co użytkownik nadal musi robić:** Sadzić, zbierać, uzupełniać materiały eksploatacyjne, przeglądać raporty, podejmować decyzje wysokiego poziomu/strategiczne — dokładnie Definicja Sukcesu z `knowledge.md`.

**Kluczowe ryzyka / niewiadome:**

- Rzadkie, lecz katastrofalne awarie bez nadzoru niszczą całą uprawę.
- Niezawodność w długim horyzoncie; bezpieczeństwo systemu fizycznego bez nadzoru; ekspozycja regulacyjna/odpowiedzialnościowa.
- „Ostatnie 10%" przypadków brzegowych to miejsce, gdzie leży niemal cały wysiłek.

---

## Notatki stratega (przeczytaj przed zatwierdzeniem kolejności)

1. **W tych siedmiu fazach kryją się dwie osie.** Fazy 1–2 rozwijają autonomię *sterowania*; Fazy 3–4 rozwijają *wiedzę/uczenie*; Fazy 5–6 je łączą. Nazwanie tego ma znaczenie, bo Faza 3 (profile) może przebiegać **częściowo równolegle** z Fazą 2, a nie ściśle po niej.

2. **Bezpieczeństwo, tryb awaryjny i obserwowalność są przekrojowe, nie fazowe.** Luka w zabezpieczeniu tolerowana w Fazie 2 staje się utratą całej uprawy w Fazie 6. Buduj je na każdym szczeblu.

3. **Zacznij zbierać oznaczone wyniki przed Fazą 4.** Koło zamachowe Cyfrowego Bliźniaka to prawdziwa przewaga, ale jest bezwartościowe bez prawdy źródłowej o zbiorach. Rejestruj wyniki nawet w fazach ręcznych, aby Faza 4 nie startowała od N=0.

4. **Od Fazy 5 wzwyż ograniczeniem jest zaufanie, nie technologia.** Wyjaśnialność i rzetelna kalibracja pewności to funkcje produktu, nie polerowanie.

5. **Możliwa zmiana priorytetów do rozważenia:** Faza 3 daje największy pojedynczy spadek „użytkownik potrzebuje wiedzy agronomicznej". Jeśli celem jest wczesna adopcja, jest argument, by wyciągnąć cienki wycinek Profili Uprawy do przodu, przed pełną dojrzałością automatyzacji czujnikowej.
