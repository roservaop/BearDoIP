# 🐻 Bear DoIP — diagnoză auto pe Windows

Proiect **separat** de aplicația Android (AKSOP Diag), pentru Windows, unde poți folosi
adaptoare profesionale **acum**:

- **DoIP** (ISO 13400 / Ethernet) — pentru **SDConnect 4** în mod DoIP sau orice gateway/VCI
  DoIP pe rețea (inclusiv VCI-ul propriu STM32 când e gata).
- **J2534 Pass-Thru** (CAN / ISO 15765) — pentru **Bosch KTS 560** sau orice adaptor J2534.

Numit „Bear DoIP" ca să nu-l încurci cu AKSOP (și pentru Ursu, electricianul 🐻).

> Nivel 1 (deschis legal): citire VIN, scanare ECU, citire/ștergere coduri, valori.
> Funcțiile securizate (flash, codare, chei) rămân nivel 2 — vezi dosarul de autorizare
> din proiectul Android (`docs/vci_doip/03_autorizare_Mercedes.md`).

## Cum compilezi
Ai nevoie de **.NET 8 SDK** și (opțional) Visual Studio 2022.

```
cd BearDoIP
dotnet build -c Release
dotnet run -c Release --project BearDoIP
```
sau deschizi `BearDoIP.sln` în Visual Studio și apeși Run.

## Important: 32 vs 64 biți (J2534)
Driverele J2534 (KTS 560 etc.) sunt de obicei **32-bit**, de aceea proiectul e setat pe
**x86** (`<PlatformTarget>x86</PlatformTarget>` în `BearDoIP.csproj`). Dacă DLL-ul tău
Pass-Thru e pe 64-bit, schimbă în `x64`. DoIP merge pe ambele.

## Cum folosești (interfață grafică WPF)
`dotnet run` deschide o **fereastră** cu temă întunecată:

1. Alegi transportul sus: **DoIP** (câmp de IP) sau **J2534** (listă cu driverele instalate +
   bifă 29-bit pentru Mercedes).
2. **Conectează** — DoIP face routing activation ISO 13400; J2534 deschide canalul CAN/ISO 15765.
3. Se afișează **VIN-ul** automat.
4. **Scanează + Citește coduri** — probează ECU-urile și umple tabelul cu coduri (ECU, Cod, Status).
5. **Șterge coduri** — cu confirmare, trimite UDS 14 pe fiecare ECU.
6. Jos ai un **jurnal** cu tot ce se întâmplă.

SDConnect 4 în mod DoIP pune mașina pe rețea — dai IP-ul lui la opțiunea DoIP.

## Structura codului
```
BearDoIP/
  Transport/
    IUdsTransport.cs        interfața comună (un UDS → un răspuns)
    DoipTransport.cs        client ISO 13400 (DoIP) — TCP/UDP
    J2534/
      J2534Native.cs        P/Invoke dinamic la DLL-ul Pass-Thru (+ PASSTHRU_MSG)
      J2534Registry.cs      găsește driverele J2534 din registru
      J2534Transport.cs     CAN/ISO 15765 prin J2534 (KTS 560)
  Uds/
    UdsClient.cs            UDS (ISO 14229) peste orice transport
    DtcCodec.cs             decodare coduri UDS 19 02 (fără fantome)
  Program.cs                aplicația consolă (meniu + citire)
```

## Note oneste
- **SDConnect 4** funcționează oficial cu XENTRY. În mod DoIP îl poți folosi ca punte de rețea
  pentru Bear DoIP (nivel 1). Pentru funcții securizate ai nevoie de certificatele Mercedes.
- Maparea **adresă CAN → adresă logică DoIP** per ECU e best-effort (octetul mic = adresa ECU);
  se calibrează pe hardware real.
- Codul nu face niciun „bypass" de securitate. Fără acord/token OEM, funcțiile protejate
  rămân blocate (răspuns „securityAccessDenied").

## Următorii pași
- UI grafic (WPF/WinForms) peste acest nucleu de consolă.
- Service/revizii (resetări), valori live în timp real, salvare rapoarte.
- Integrare `SecurityProvider` (nivel 2) după acordul cu Mercedes-Benz AG.
