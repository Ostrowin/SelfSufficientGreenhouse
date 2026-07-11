# SSGreenhouse — Architektura podsystemów

> ⚠️ Mirror PL może być nieaktualny — wiążąca jest wersja angielska w katalogu głównym (ostatnie zmiany: przegląd architektury 2026-07, patrz `ToDo.md`).

Wersja: 0.1

Zasada przewodnia: granice podsystemów wynikają z **tempa zmian, izolacji awarii i kierunku przepływu danych** — nie ze schludności schematu organizacyjnego. Komendy płyną z góry na dół; prawda (dane z czujników, historia) płynie z dołu do góry. Cały osąd jest skoncentrowany w jednej warstwie, aby fizyczne domeny wykonawcze pozostały proste i bezpieczne.

---

## Granice logiczne

```
┌──────────────────────────────────────────────────────────┐
│              Warstwa Interakcji z Użytkownikiem            │  sadź / zbieraj / zatwierdzaj / przeglądaj
└───────────────▲──────────────────────────┬────────────────┘
                │ raporty, alarmy, zatwierdz.│ cele, wybór profilu, nadpisania
┌───────────────┴──────────────────────────▼────────────────┐
│            Warstwa Inteligencji Uprawy  (mózg)             │  decyzje + wyjaśnienia
│    czyta: stan bieżący + Profil Uprawy + historia Bliźniaka │
└──────▲───────────────────────────────────────┬────────────┘
       │ pełna historia                          │ pożądane wartości zadane (per domena)
       │                                         ▼
┌──────┴─────────────┐          ┌───────────────────────────────────┐
│ System Danych i    │          │  Orkiestracja Sterowania / Arbiter │  rozwiązuje konflikty, sekwencjonuje
│ Historii (Bliźniak)│◄─────────┤  (dodany — brakowało)             │
└──────▲─────────────┘  zdarz.  └────┬──────────────┬──────────────┬┘
       │                             ▼              ▼              ▼
       │                      ┌──────────┐  ┌────────────┐  ┌────────────┐
       │                      │ Klimat   │  │ Nawadnianie│  │ Nawożenie  │  kontrolery domenowe
       │                      └────┬─────┘  └─────┬──────┘  └─────┬──────┘
       │                           └──────────────┼───────────────┘
       │                                          ▼
┌──────┴───────────┐  budżet   ┌────────────────────────────────────┐
│ Zarządzanie      │◄─────────►│  Warstwa Bramki Urządzeń            │  czujniki + aktuatory
│ Energią          │           │  (dawniej: Warstwa Sieci Czujników) │
└──────────────────┘           └──────────────────┬─────────────────┘
                                                  ▼  sprzęt fizyczny
┌────────────────────────────────────────────────────────────────────┐
│  Strażnik Bezpieczeństwa i Trybu Awaryjnego  (dodany) — przekrojowy, │
│  może zawetować każdą komendę od Inteligencji w dół; posiada blokady  │
└────────────────────────────────────────────────────────────────────┘
```

---

## Podsystemy

### 1. Warstwa Bramki Urządzeń *(zmieniona z „Warstwy Sieci Czujników")*

- **Odpowiedzialność:** Jedyna granica rozmawiająca ze sprzętem fizycznym — w obu kierunkach. Przyjmuje odczyty czujników i wysyła komendy do aktuatorów. Translacja protokołów, tożsamość urządzeń, monitoring stanu/heartbeat, buforowanie offline, potwierdzanie komend.
- **Wejścia:** Surowe sygnały czujników; komendy do aktuatorów od kontrolerów domenowych.
- **Wyjścia:** Znormalizowane, ostemplowane czasem, oznaczone jakością odczyty; status potwierdzenia/awarii komendy.
- **Zależy od:** Niczego powyżej (jest podłogą).
- **Dlaczego istnieje:** Izoluje całą platformę od zmian sprzętu/protokołów. Pierwotna „Warstwa Sieci Czujników" obejmowała tylko wejścia — komendy do aktuatorów potrzebują *tej samej* abstrakcji (tożsamość, obsługa offline, potwierdzenie), więc została poszerzona o oba kierunki. Rozdzielenie odczytu i wykonawstwa na dwie warstwy sprzętowe dublowałoby logikę łączności i stanu zdrowia. DRY.

### 2. System Sterowania Klimatem

- **Odpowiedzialność:** Utrzymywać środowisko powietrza/światła — temperaturę, wilgotność, CO₂, wentylację, doświetlanie **oraz aktywne chłodzenie (automatyczne cieniowanie + wymuszona wentylacja)** — względem wartości zadanych. Podczas nasilających się fal upałów chłodzenie stoi na równi z grzaniem, nie poniżej.
- **Wejścia:** Wartości zadane środowiska (od Arbitra); odczyty czujników klimatu; budżet energii.
- **Wyjścia:** Komendy aktuatorów (wietrzniki, grzałka, wentylatory, oświetlenie); status osiągnięte-vs-cel.
- **Zależy od:** Bramki Urządzeń, Orkiestracji Sterowania, Zarządzania Energią, Strażnika Bezpieczeństwa.
- **Dlaczego istnieje:** Spójna domena fizyczna z własnymi aktuatorami i pętlami sterowania. Trzymana osobno, bo jej tryby awarii i tempo różnią się od wody/składników.

### 3. System Nawadniania

- **Odpowiedzialność:** Dostarczać wodę — objętość, czas, adresowanie stref — by trafić w cele wilgotności/strategii wodnej.
- **Wejścia:** Wartości zadane nawadniania; wilgotność podłoża, przepływ, poziom zbiornika; budżet energii/wody.
- **Wyjścia:** Komendy pomp/zaworów; status dostarczonej objętości i usterek.
- **Zależy od:** Bramki Urządzeń, Orkiestracji Sterowania, Strażnika Bezpieczeństwa.
- **Dlaczego istnieje:** Odrębne aktuatory (pompy, zawory) i odrębny katastrofalny tryb awarii (zalanie / praca na sucho), który wymaga własnych zabezpieczeń.

### 4. System Zarządzania Składnikami (Nawożenie)

- **Odpowiedzialność:** Dozować składniki odżywcze i zarządzać chemią roztworu (EC/pH), zwykle wstrzykiwane w linię wodną (fertygacja).
- **Wejścia:** Cele strategii odżywiania; czujniki EC/pH; poziomy zbiorników/zapasów.
- **Wyjścia:** Komendy dozowania; status mieszaniny; sygnały niskiego stanu materiałów.
- **Zależy od:** Nawadniania (współdzieli fizyczną pętlę wodną), Bramki Urządzeń, Orkiestracji Sterowania, Strażnika Bezpieczeństwa.
- **Dlaczego istnieje:** Logika składników (chemia, proporcje, dryf) jest naprawdę inna niż „przesuń wodę". Ale współdzieli sprzęt z Nawadnianiem, więc traktuj te dwa jako instancje wspólnego wzorca *Dostarczania Zasobów*, nie odrębne silosy (zob. notatki o konsolidacji).

### 5. Warstwa Inteligencji Uprawy

- **Odpowiedzialność:** Mózg. Przekształcać stan bieżący + aktywny Profil Uprawy + historię Cyfrowego Bliźniaka w decyzje: wartości zadane per etap wzrostu, wykrywanie anomalii, predykcje i rekomendacje ulepszeń profilu. Każda istotna decyzja niesie wyjaśnienie. Obejmuje przewidywanie fal upałów (historia Bliźniaka + prognoza pogody), które napędza wyprzedzające nawadnianie dla chłodzenia ewaporacyjnego oraz proaktywne cieniowanie/wentylację.
- **Wejścia:** Znormalizowany stan; aktywny Profil Uprawy; historia Bliźniaka; cel/bariery użytkownika.
- **Wyjścia:** Pożądane wartości zadane (do Arbitra, nie wprost do aktuatorów); rekomendacje, alarmy, wyjaśnienia (do użytkownika); obserwacje (do Bliźniaka).
- **Zależy od:** Danych i Historii, Zarządzania Profilami Uprawy, Bramki Urządzeń (odczyt stanu).
- **Dlaczego istnieje:** Skupia cały osąd w jednym miejscu, aby domeny wykonawcze pozostały proste i bezpieczne. Izolacja „myślenia" pozwala ewoluować od reguł → modeli uczonych bez dotykania warstw fizycznych.

### 6. System Zarządzania Energią

- **Odpowiedzialność:** Śledzić i alokować energię (oraz jej wytwarzanie, jeśli off-grid/solar); udostępniać budżety i przesuwać obciążenia dyskrecjonalne w tanie/dostępne okna.
- **Wejścia:** Pobór mocy, wytwarzanie, stan magazynu, taryfa/dostępność; żądane obciążenia od kontrolerów domenowych.
- **Wyjścia:** Budżety/pozwolenia energetyczne; sygnały odroczenia; historia zużycia.
- **Zależy od:** Bramki Urządzeń, Danych i Historii.
- **Dlaczego istnieje:** „Samowystarczalność" jest w nazwie produktu — autonomia energetyczna to długoterminowo pierwszorzędna sprawa. Ale może startować cienko (jako polityka, którą konsultuje Arbiter) i urosnąć w pełny podsystem dopiero, gdy pojawi się wytwarzanie/magazynowanie.

### 7. System Danych i Historii (Cyfrowy Bliźniak)

- **Odpowiedzialność:** Rejestr danych i koło zamachowe uczenia. Utrwalać per uprawę historię czujników, zdjęcia, zdarzenia, interwencje, predykcje i wyniki zbiorów. Serwować historię do Inteligencji i raporty do użytkownika.
- **Wejścia:** Wszystko — odczyty, decyzje, zdarzenia, rejestrowane przez użytkownika dane o zbiorach/jakości (prawda źródłowa).
- **Wyjścia:** Odpytywalna historia; zbiory danych do uczenia; dane raportów.
- **Zależy od:** Niczego powyżej funkcjonalnie (jest ujściem/źródłem; wszystko do niego zapisuje).
- **Dlaczego istnieje:** Optymalizacja między uprawami jest niemożliwa bez trwałej, oznaczonej historii. To przewaga — chroń jej schemat.

### 8. Warstwa Interakcji z Użytkownikiem

- **Odpowiedzialność:** Okno i sterowanie dla człowieka — wybór profilu/celu, rejestrowanie sadzenia/zbiorów, przegląd raportów i wyjaśnień, zatwierdzanie decyzji o niskiej pewności, nadpisania.
- **Wejścia:** Raporty, alarmy, prośby o zatwierdzenie decyzji.
- **Wyjścia:** Cele, wybór profilu, zatwierdzenia, ręczne nadpisania, dane o zbiorach/jakości.
- **Zależy od:** Inteligencji Uprawy, Danych i Historii, Zarządzania Profilami Uprawy.
- **Dlaczego istnieje:** Skupia wszystkie sprawy zwrócone do człowieka, aby rdzeń autonomii miał jeden czysty interfejs do „człowieka", niezależnie od powierzchni (web/aplikacja/głos).

---

## Dodane podsystemy (luki w pierwotnej liście)

### A. Orkiestracja Sterowania / Arbiter Wartości Zadanych — wysoki priorytet

- **Odpowiedzialność:** Stać między mózgiem a kontrolerami domenowymi. Przyjmować pożądane wartości zadane od Inteligencji, rozwiązywać konflikty międzydomenowe (nawadnianie podnosi wilgotność, gdy klimat osusza; oświetlenie dodaje ciepło, które wietrzniki muszą odprowadzić), sekwencjonować działania i egzekwować budżety energii.
- **Wejścia:** Pożądane wartości zadane od Inteligencji; budżety energii; bieżące stany domen.
- **Wyjścia:** Zarbitrowane, zsekwencjonowane wartości zadane do każdego kontrolera domenowego.
- **Zależy od:** Inteligencji Uprawy, Zarządzania Energią, kontrolerów domenowych, Strażnika Bezpieczeństwa.
- **Dlaczego istnieje:** Pierwotna lista ma jeden mózg i trzy niezależne domeny wykonawcze bez koordynatora — więc będą ze sobą walczyć. To najważniejsza luka strukturalna. Bez niego „autonomiczny" znaczy „trzy kontrolery oscylujące".

### B. Strażnik Bezpieczeństwa i Trybu Awaryjnego — najwyższy priorytet

- **Odpowiedzialność:** Przekrojowa władza posiadająca twarde blokady (brak pracy pompy na sucho, brak przegrzania, ochrona przed mrozem), mogąca zawetować lub nadpisać każdą komendę. Definiuje bezpieczny stan przy utracie czujnika lub łączności.
- **Wejścia:** Surowy/znormalizowany stan czujników; każda wychodząca komenda (do weta).
- **Wyjścia:** Werdykty zezwól/zawetuj; wymuszone komendy stanu bezpiecznego; zdarzenia bezpieczeństwa do Bliźniaka.
- **Zależy od:** Bramki Urządzeń (odczyt + wykonawstwo awaryjne).
- **Dlaczego istnieje:** System bez nadzoru, który może fizycznie zaszkodzić całej uprawie, potrzebuje strażnika prostszego i bardziej godnego zaufania niż inteligencja, którą pilnuje. Nigdy nie zakopuj tego wewnątrz kontrolerów domenowych — jeden niezależny strażnik jest audytowalny; rozproszone sprawdzenia nie są.

### C. Zarządzanie Profilami Uprawy — średni priorytet

- **Odpowiedzialność:** Autorować, wersjonować, walidować i przechowywać Profile Uprawy (przepisy). Odrębne od Inteligencji, która je konsumuje.
- **Wejścia:** Nowe/edytowane profile; rekomendacje ulepszeń profilu od Inteligencji.
- **Wyjścia:** Zwalidowane, zwersjonowane profile; aktywny profil dla uprawy.
- **Zależy od:** Danych i Historii.
- **Dlaczego istnieje:** Profile są kluczową koncepcją w dokumentach projektu, ale nie miały miejsca na liście. Przechowywanie/wersjonowanie/pochodzenie przepisu to inna sprawa niż podejmowanie decyzji w czasie rzeczywistym, a profile są współdzielone/wielokrotnie używane między uprawami.

*Opcjonalnie, do odroczenia:* sprawa Eskalacji/Powiadomień (decydowanie, kiedy system MUSI dotrzeć do człowieka) może zacząć jako wycinek Warstwy Interakcji z Użytkownikiem i awansować na własny podsystem dopiero, gdy logika eskalacji się rozrośnie.

---

## Decyzje o nadmiernej złożoności / konsolidacji

1. **Klimat / Nawadnianie / Nawożenie to trzy domeny jednego wzorca.** Nie buduj ich jako trzech niepowiązanych silosów. Wszystkie „czytają cel → sterują aktuatorami → raportują osiągnięcie", rządzone przez Arbitra i pilnowane przez Strażnika. Zdefiniuj ten wzorzec raz; te trzy to instancje. Nawożenie szczególnie współdzieli fizyczną pętlę wodną Nawadniania (fertygacja) — trzymaj logikę osobno, współdziel ścieżkę sprzętową.

2. **Zarządzanie Energią: zacznij jako polityka, nie platforma.** W MVP to „nie nakładaj grzałki + oświetlenia w szczycie", co jest regułą, którą może trzymać Arbiter. Awansuj na pełny podsystem dopiero, gdy realnie pojawi się wytwarzanie/magazynowanie (solar, bateria). Budowanie pełnej wersji od razu wydaje token innowacji, którego jeszcze nie potrzebujesz.

3. **Warstwa Sieci Czujników była za wąska, nie za szeroka** — poszerzona w Bramkę Urządzeń, nic nie wycięto. Ścieżka komend do aktuatorów nie miała właściciela; to była ukryta luka, nie redundancja.

**Zestaw wynikowy:** Bramka Urządzeń, Klimat, Nawadnianie, Nawożenie, Inteligencja Uprawy, Energia, Cyfrowy Bliźniak, Interakcja z Użytkownikiem — plus **Arbiter** i **Strażnik Bezpieczeństwa** (dwie prawdziwe luki) oraz **Zarządzanie Profilami Uprawy**. Energia pozostaje cienka, dopóki nie pojawi się wytwarzanie.
