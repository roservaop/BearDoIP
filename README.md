# 🐻 Bear DoIP — diagnoză auto profesională pe Windows

Aplicație Windows (C# / .NET 8 / WPF) pentru diagnoză cu adaptoare profesionale:

- **DoIP** (ISO 13400 / Ethernet) — SDConnect 4 în mod DoIP sau orice gateway/VCI DoIP (inclusiv VCI-ul propriu STM32H7).
- **J2534 Pass-Thru** (CAN / ISO 15765) — Bosch KTS 560 sau orice adaptor J2534 04.04.

Numită „Bear DoIP" pentru Ursu, electricianul 🐻.

## Organizare pe niveluri

Tot meniul există de la început (structură finală, ca la KTS/Jaltest/Texa); fiecare nivel se activează
când e implementat.

| Nivel | Ecrane | Stare |
|---|---|---|
| **1 · Service de bază** | Vehicul & calculatoare · Coduri de eroare · Valori reale · Resetări service · Raport · Consolă expert | ✅ implementat (v0.2) |
| **2 · Funcții avansate** | Teste actuatori · Adaptări & învățări · Calibrări | 🟡 pregătit (meniu, motor proceduri, UDS 2F/31) |
| **3 · Securizat OEM** | Codare/SCN · Programare · Chei & imobilizator | 🔒 blocat — necesită acord OEM (`ISecurityProvider`) |

Constanta `FeatureCatalog.ImplementedLevel` (Core/Features.cs) spune ce nivel e activ.

## Ce face nivelul 1

- **Conectare** DoIP (cu „Caută" = discovery UDP 13400, VIN din anunț) sau J2534 (driverele din registru).
  Profil vehicul: Mercedes-Benz 29-bit, generic 11-bit, generic 29-bit. Tensiunea bateriei din adaptor (J2534).
- **Vehicul & calculatoare**: scanare (DoIP: TesterPresent funcțional + fizic; CAN: probare adrese),
  nume din DID F197, identificare completă (F187/F18A/F18C/F191/F194/F195…), VIN automat.
- **Coduri de eroare**: UDS 19 02 pe toate calculatoarele (fallback OBD 03/07), filtrare coduri fantomă,
  status decodat pe biți, tip defect (FTB) în clar, descrieri SAE + fișiere OEM, freeze frame (19 04,
  valorile F4xx decodate), date extinse (19 06), ștergere per calculator sau global (14, fallback OBD 04),
  recitire automată după ștergere.
- **Valori reale**: detectare automată PID-uri OBD (serviciul 01 sau UDS 22 F4xx), DID-uri OEM din fișiere,
  min/max, grafic, ritm 200/500/1000 ms, înregistrare CSV.
- **Resetări service**: motor de proceduri din fișiere JSON (sesiune, citire, scriere, rutine, așteptare
  rezultat, reset, ștergere, mesaje către tehnician). Procedurile nevalidate cer confirmare suplimentară.
- **Raport**: HTML pentru client (→ PDF din browser) + CSV coduri.
- **Consolă expert**: cereri UDS manuale, trace complet, export — pentru validarea DID/RID-urilor înainte
  de a le pune într-o procedură.

## Date editabile (Documents\BearDoIP)

La prima pornire se creează:

```
proceduri\     proceduri service (JSON)        — vezi _SABLON_procedura.json
valori\        DID-uri OEM pentru Valori reale — vezi _SABLON_valori.json
coduri\        descrieri coduri OEM            — vezi _SABLON_coduri.json
rapoarte\      rapoarte generate
inregistrari\  CSV valori reale + trace UDS
```

Fișierele care încep cu `_` sunt șabloane și sunt ignorate. **Nu există date OEM inventate în aplicație**:
resetările service specifice (ex. ASSYST Mercedes) se adaugă din date reale (ODX/CBF, documentație OEM
sau trace propriu validat pe mașină).

## Build

Build în cloud prin GitHub Actions (`.github/workflows/build.yml`) → artifact `BearDoIP-win-x86`
(un singur `.exe`, self-contained, rulează fără .NET instalat).

Local: .NET 8 SDK → `dotnet publish BearDoIP/BearDoIP.csproj -c Release -r win-x86 --self-contained true -p:PublishSingleFile=true`.

**x86** pentru driverele J2534 pe 32-bit (KTS). Dacă DLL-ul Pass-Thru e pe 64-bit → `x64` în `.csproj`.

## Structura codului

```
BearDoIP/
  Core/        niveluri (Features), sesiune serializată (DiagSession), context partajat, profile vehicul,
               fișiere de date + șabloane, ISecurityProvider (nivel 3, neactivat)
  Transport/   IUdsTransport · DoipTransport · J2534/ (Native, Registry, Transport)
  Uds/         UdsClient (10/11/14/19/22/27/2E/2F/31/3E + OBD 01/03/04/07/09), DtcCodec, NRC, Hex
  Obd/         PID-uri SAE J1979 cu formule
  Modules/     EcuScanner, DtcService, DtcDatabase, LiveData, Procedures (motor), ReportWriter
  Views/       ecranele (UserControl) + PlaceholderView pentru nivelurile 2/3
  MainWindow   bară adaptor/vehicul, meniu lateral pe niveluri, jurnal
```

Un VCI propriu (STM32H7) trebuie doar să implementeze `IUdsTransport`; restul aplicației rămâne neschimbat.
