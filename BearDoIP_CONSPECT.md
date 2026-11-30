# 🐻 Bear DoIP — conspect de preluare (pentru chat nou)

> Lipește acest document la începutul unui chat nou ca să continuăm **Bear DoIP** fără pierdere de context.
> (Aplicația Android „AKSOP Diag" rămâne separat.)

## Cine și ce
- Sunt **producător de sisteme/echipamente de diagnoză auto**, vorbesc română.
- **Bear DoIP** = aplicație **Windows** de diagnoză profesională (stil KTS / Jaltest / Texa), numită pentru colegul „Ursu".
- Adaptoare acum: **DoIP** (SDConnect 4 în mod DoIP / orice gateway) și **J2534** (Bosch KTS 560 / orice Pass-Thru).
- Țintă: propriul VCI pe **STM32H7** (implementează doar `IUdsTransport`).

## Stack
C# / .NET 8 / WPF, `net8.0-windows`, **x86** (drivere J2534 pe 32-bit), `AllowUnsafeBlocks`, fără pachete NuGet.
Repo privat **`roservaop/BearDoIP`**, build GitHub Actions → artifact **`BearDoIP-win-x86`** (single-file, self-contained).

## Arhitectură (v0.2 — restructurată pe niveluri)
```
Core/      Features.cs (AccessLevel + FeatureCatalog + ImplementedLevel), DiagSession (acces serializat la magistrală
           + trace), DiagContext (stare partajată), VehicleProfile, DataFiles + Templates, Security (ISecurityProvider)
Transport/ IUdsTransport (Name, Open, SetTarget, Request, ProbeTimeoutMs, DiscoverEcus, ReadBatteryVoltage)
           DoipTransport (0x78, drenare răspunsuri întârziate, verificare adresă sursă, discovery funcțional 0xE400)
           J2534/ (StopMsgFilter înainte de filtru nou, CLEAR_RX_BUFFER, READ_VBATT, 11/29-bit fixat la Open)
Uds/       UdsClient, DtcCodec (FTB + status), NrcText, HexUtil
Obd/       ObdPids (formule SAE J1979, citibile și ca UDS 22 F4xx)
Modules/   EcuScanner, DtcService, DtcDatabase+GenericDtcs, LiveData, Procedures (motor JSON), ReportWriter
Views/     VehicleView, DtcView, LiveView, ServiceView, ReportView, ExpertView, PlaceholderView (N2/N3)
```

## Niveluri
- **Nivel 1 (implementat):** vehicul & calculatoare (scanare, identificare, VIN), coduri (citire/ștergere, status,
  FTB, freeze frame, date extinse, fallback OBD), valori reale (OBD/F4xx + DID OEM din fișiere, grafic, CSV),
  resetări service (motor de proceduri JSON), raport HTML/CSV, consolă expert + trace.
- **Nivel 2 (pregătit, neimplementat):** teste actuatori (2F/31), adaptări & învățări (DPF, clapetă, injectoare),
  calibrări. Motorul de proceduri are deja `routine` și `routineResult`.
- **Nivel 3 (blocat):** codare/SCN, flash, chei. Doar printr-un `ISecurityProvider` autorizat după acord
  Mercedes-Benz AG (B2B Connect) / broker Bosch SDA; chei → SERMI (CAB + UMAS). Fără bypass.

## Date editabile — Documents\BearDoIP
`proceduri\` · `valori\` · `coduri\` · `rapoarte\` · `inregistrari\`. Fișierele `_*.json` = șabloane (ignorate).
Resetările service OEM **nu sunt incluse** (nu se inventează DID/RID): se adaugă din ODX/CBF, documentație OEM
sau trace propriu, validate cu Consola expert, apoi `"validated": true`.

## Stare / pași următori
1. Push v0.2 → build Actions verde? (codul nu a putut fi compilat în mediul AI — erorile se trimit și se repară).
2. Test pe mașină: J2534 KTS (29-bit Mercedes) și DoIP SDConnect — scanare, coduri, valori reale.
3. Calibrare adresare DoIP pe hardware real (adrese logice Mercedes, adresa funcțională).
4. Prima procedură reală de resetare service validată pe vehicul.
5. Apoi nivel 2: ecran Teste actuatori pe motorul de proceduri existent.

## Referințe tehnice
- DoIP header: `02 FD | tip(2) | lungime(4)`; port 13400. Discovery 0x0001→0x0004, routing 0x0005→0x0006 (0x10 OK),
  diag 0x8001 (sursă+țintă+UDS), ACK 0x8002, NACK 0x8003. Tester 0x0E80.
- Mercedes W213 (test 30.11.2026, KTS 560): pe 29-bit răspund doar 0x59/0x5A (OBD). Calculatoarele Mercedes sunt pe CAN 11-bit cu perechi de id OEM → v0.3 le găsește cu scanare CAN brută 0x400–0x7FF (02 3E 00). Profil implicit: „Mercedes-Benz · CAN 11-bit”.
- UDS: 10 sesiune, 11 reset, 14 ștergere, 19 02/04/06 coduri, 22 citire, 27 securitate, 2E scriere, 2F I/O, 31 rutine,
  3E tester present. Pozitiv = SID+0x40, NRC 0x78 = în așteptare.
- Status DTC relevant = biții 0/2/3/5 (mască 0x2D); FTB = al 3-lea octet al codului.
