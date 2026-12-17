namespace BearDoIP.Core;

/// <summary>Default files written to Documents\BearDoIP on first run.</summary>
internal static class Templates
{
    public const string Procedure = """
        // ȘABLON — fișierele care încep cu "_" sunt IGNORATE de aplicație.
        // Copiază fișierul, redenumește-l (ex: mb_w205_reset_service.json), completează valorile
        // REALE (ODX/CBF, documentație OEM sau trace propriu de pe mașină) și pune "validated": true
        // abia după ce ai testat-o pe vehicul. Procedurile nevalidate cer confirmare suplimentară.
        //
        // "ecu":   "ask" | "obd" | "0x10" | "role:Ușă față stânga" (găsit din topologia scanată)
        // "level": 1 = Resetări service | 2 = funcții avansate (vizibile când nivelul 2 e activ)
        //
        // Tipuri de pași:
        //   session        { "value": 3 }                       0x10 (1=default, 3=extins)
        //   testerPresent  { }                                   0x3E 00
        //   read           { "did": "0xF190", "expect": "57" }   0x22, opțional verifică începutul datelor
        //   write          { "did": "0x1234", "data": "00 01" }  0x2E
        //   routine        { "rid": "0x0203", "sub": 1, "data": "", "expect": "" }  0x31
        //   routineResult  { "rid": "0x0203", "expect": "00", "timeoutMs": 30000 } 0x31 03 până la rezultat
        //   ecuReset       { "value": 1 }                        0x11
        //   clearDtc       { }                                   0x14 FFFFFF
        //   security       { "value": 1 }                        0x27 — NIVEL 3, refuzat fără autorizare OEM
        //   raw            { "data": "31 01 02 03" }             cerere brută, verifică răspuns pozitiv
        //   delay          { "ms": 1000 }
        //   message        { "text": "Pornește motorul și apasă Da." }
        // Orice pas poate avea "optional": true (eșecul nu oprește procedura) și "ecu": "0x.." (alt calculator).
        {
          "id": "exemplu-reset-service",
          "title": "Resetare interval service (EXEMPLU — de completat)",
          "category": "Resetări service",
          "brand": "Mercedes-Benz",
          "level": 1,
          "validated": false,
          "ecu": "ask",
          "description": "Ce face procedura, pe ce modele/an a fost verificată și de cine.",
          "preconditions": [ "Contact pus (KL15)", "Motor oprit", "Tensiune baterie peste 12 V" ],
          "steps": [
            { "type": "session", "value": 3 },
            { "type": "read", "did": "0xF190", "optional": true },
            { "type": "message", "text": "Confirmi resetarea intervalului de service?" },
            { "type": "write", "did": "0x0000", "data": "00" },
            { "type": "session", "value": 1, "optional": true }
          ]
        }
        """;

    public const string ObdClear = """
        {
          "id": "generic-obd-stergere",
          "title": "Ștergere coduri OBD (mod 04)",
          "category": "Utilitare",
          "brand": "*",
          "level": 1,
          "validated": true,
          "ecu": "obd",
          "description": "Șterge codurile de emisii (OBD) și datele de monitorizare (readiness) din calculatorul motor, prin serviciul standard SAE J1979 mod 04. Martorul MIL se stinge dacă defectul nu mai este prezent.",
          "preconditions": [ "Contact pus (KL15)", "Motor oprit" ],
          "steps": [
            { "type": "message", "text": "Se șterg codurile OBD și starea readiness (monitorizările trebuie refăcute prin rulare). Continui?" },
            { "type": "raw", "data": "04" }
          ]
        }
        """;

    public const string CommTest = """
        {
          "id": "generic-test-comunicare",
          "title": "Test comunicare + identificare",
          "category": "Utilitare",
          "brand": "*",
          "level": 1,
          "validated": true,
          "ecu": "ask",
          "description": "Doar citire: verifică dacă un calculator răspunde și afișează datele de identificare standard ISO 14229. Bun pentru a verifica adresarea înainte de a scrie o procedură nouă.",
          "preconditions": [ "Contact pus (KL15)" ],
          "steps": [
            { "type": "testerPresent" },
            { "type": "read", "did": "0xF190", "optional": true },
            { "type": "read", "did": "0xF197", "optional": true },
            { "type": "read", "did": "0xF187", "optional": true },
            { "type": "read", "did": "0xF18A", "optional": true },
            { "type": "read", "did": "0xF191", "optional": true },
            { "type": "read", "did": "0xF195", "optional": true }
          ]
        }
        """;

    public const string EcuRestart = """
        {
          "id": "generic-restart-calculator",
          "title": "Restart calculator (ECU reset)",
          "category": "Utilitare",
          "brand": "*",
          "level": 1,
          "validated": true,
          "ecu": "ask",
          "description": "Trimite UDS 11 01 (hard reset). Calculatorul repornește ca la scoaterea și punerea contactului. Util după anumite reglaje sau când un calculator nu mai răspunde corect.",
          "preconditions": [ "Contact pus (KL15)", "Motor oprit", "Vehicul staționar" ],
          "steps": [
            { "type": "message", "text": "Calculatorul selectat va reporni. Continui?" },
            { "type": "ecuReset", "value": 1 },
            { "type": "delay", "ms": 2000 },
            { "type": "testerPresent", "optional": true }
          ]
        }
        """;

    public const string LiveDefs = """
        // ȘABLON valori reale OEM — copiază fără "_" în nume și completează cu DID-uri REALE.
        // "ecu": adresa calculatorului ("0x10") sau "*" pentru oricare.
        // Valoare = (întreg din octeții [start, start+len) big-endian) * scale + offset
        // "format": "num" (implicit) | "hex" | "ascii"
        {
          "brand": "Mercedes-Benz",
          "ecu": "0x10",
          "params": [
            { "name": "Exemplu temperatură", "unit": "°C", "did": "0x0000", "start": 0, "len": 1, "signed": false, "scale": 1, "offset": -40 },
            { "name": "Exemplu presiune", "unit": "bar", "did": "0x0000", "start": 0, "len": 2, "scale": 0.01, "offset": 0 }
          ]
        }
        """;
   public const string CentralLockUnlock = """
        {
          "id": "w907_descuiere_centralizata",
          "title": "W907 – descuiere centralizată (J2534)",
          "category": "Caroserie",
          "brand": "Mercedes-Benz",
          "level": 2,
          "validated": false,
          "ecu": "0x370",
          "description": "Secvență de cadre CAN pe magistrala de confort, cu confirmare de stare. Necesită adaptor J2534 pe CAN 11 biți, 500 kbit/s.",
          "preconditions": [ "Vehicul staționar", "Contact pus", "Adaptor J2534 (nu DoIP)" ],
          "steps": [
            { "type": "message", "text": "Se descuie centralizat. Continui?" },
            { "type": "rawframe", "frame": "0x04AF", "data": "0F 05 00 3F" },
            { "type": "rawframe", "frame": "0x04BD", "data": "0A" },
            { "type": "rawframe", "frame": "0x050B", "data": "00 0B 00 00 04 00 00 00" },
            { "type": "rawframe", "frame": "0x04BD", "data": "02" },
            { "type": "rawframe", "frame": "0x04D3", "data": "FF 00 00 00 00 00 00 00" },
            { "type": "rawframe", "frame": "0x02C0", "data": "00 80 61 06 05 00 00 00" },
            { "type": "rawframe", "frame": "0x03A4", "data": "00 00 00 00 00 00 00 00" },
            { "type": "waitframe", "frame": "0x0370", "byte": 1, "expect": "22", "timeoutMs": 3000 },
            { "type": "waitframe", "frame": "0x0307", "byte": 1, "expect": "11 11 15", "timeoutMs": 3000 }
          ]
        }
        """;

    public const string CentralLockLock = """
        {
          "id": "w907_incuiere_centralizata",
          "title": "W907 – încuiere centralizată (J2534)",
          "category": "Caroserie",
          "brand": "Mercedes-Benz",
          "level": 2,
          "validated": false,
          "ecu": "0x370",
          "description": "Secvență de cadre CAN pe magistrala de confort, cu confirmare de stare. Necesită adaptor J2534 pe CAN 11 biți, 500 kbit/s.",
          "preconditions": [ "Vehicul staționar", "Contact pus", "Adaptor J2534 (nu DoIP)" ],
          "steps": [
            { "type": "message", "text": "Se încuie centralizat. Continui?" },
            { "type": "rawframe", "frame": "0x04AF", "data": "0F 05 00 3F" },
            { "type": "rawframe", "frame": "0x04BD", "data": "0A" },
            { "type": "rawframe", "frame": "0x050B", "data": "00 0B 00 00 08 00 00 00" },
            { "type": "rawframe", "frame": "0x04BD", "data": "02" },
            { "type": "rawframe", "frame": "0x04D3", "data": "FF 00 00 00 00 00 00 00" },
            { "type": "rawframe", "frame": "0x02C0", "data": "00 80 65 06 03 00 00 00" },
            { "type": "rawframe", "frame": "0x03A4", "data": "00 00 00 00 00 00 00 00" },
            { "type": "waitframe", "frame": "0x0370", "byte": 1, "expect": "11", "timeoutMs": 3000 },
            { "type": "waitframe", "frame": "0x0307", "byte": 1, "expect": "22 22 2A", "timeoutMs": 3000 }
          ]
        }
        """;         
    public const string RoleUnlock = """
        {
          "id": "mb_descuiere_pe_roluri",
          "title": "Descuiere centralizată pe roluri (schelet — de completat)",
          "category": "Caroserie",
          "brand": "Mercedes-Benz",
          "level": 2,
          "validated": false,
          "ecu": "role:Ușă față stânga",
          "description": "Merge pe modulele de uși găsite la scanare, fără adrese scrise de mână. Completează DID-ul sau rutina reală după ce o descoperi cu Exploratorul DID.",
          "preconditions": [ "Vehicul staționar", "Contact pus", "Topologie scanată înainte" ],
          "steps": [
            { "type": "message", "text": "Se descuie centralizat prin modulele de uși. Continui?" },
            { "type": "testerPresent" },
            { "type": "session", "value": 3 },
            { "type": "read", "did": "0xF190", "optional": true },
            { "type": "write", "did": "0x0000", "data": "01", "optional": true, "note": "de completat: DID descuiere ușă stânga" },
            { "type": "session", "value": 3, "ecu": "role:Ușă față dreapta" },
            { "type": "write", "did": "0x0000", "data": "01", "ecu": "role:Ușă față dreapta", "optional": true, "note": "de completat: DID descuiere ușă dreapta" },
            { "type": "session", "value": 1, "optional": true },
            { "type": "session", "value": 1, "ecu": "role:Ușă față dreapta", "optional": true }
          ]
        }
        """;

    public const string RoleLock = """
        {
          "id": "mb_incuiere_pe_roluri",
          "title": "Încuiere centralizată pe roluri (schelet — de completat)",
          "category": "Caroserie",
          "brand": "Mercedes-Benz",
          "level": 2,
          "validated": false,
          "ecu": "role:Ușă față stânga",
          "description": "Perechea procedurii de descuiere. Aceiași pași, cu valoarea de încuiere în loc de descuiere.",
          "preconditions": [ "Vehicul staționar", "Contact pus", "Topologie scanată înainte", "Toate ușile închise" ],
          "steps": [
            { "type": "message", "text": "Se încuie centralizat prin modulele de uși. Continui?" },
            { "type": "testerPresent" },
            { "type": "session", "value": 3 },
            { "type": "read", "did": "0xF190", "optional": true },
            { "type": "write", "did": "0x0000", "data": "00", "optional": true, "note": "de completat: DID încuiere ușă stânga" },
            { "type": "session", "value": 3, "ecu": "role:Ușă față dreapta" },
            { "type": "write", "did": "0x0000", "data": "00", "ecu": "role:Ușă față dreapta", "optional": true, "note": "de completat: DID încuiere ușă dreapta" },
            { "type": "session", "value": 1, "optional": true },
            { "type": "session", "value": 1, "ecu": "role:Ușă față dreapta", "optional": true }
          ]
        }
        """;
    public const string EzsUnlock = """
        {
          "id": "mb_deblocare_ezs",
          "title": "Deblocare EZS / imobilizator (nivel 0x39)",
          "category": "Securizat",
          "brand": "Mercedes-Benz",
          "level": 3,
          "validated": false,
          "ecu": "role:Contact / imobilizator",
          "description": "Sesiune extinsă, apoi 0x27 0x39 cu cheie calculată automat din seed (Ed25519ph, 32 octeți). Seed-urile de 8 octeți sunt refuzate cu mesaj, fără cheie greșită.",
          "preconditions": [ "Contact pus", "Vehicul staționar", "Tensiune peste 12 V" ],
          "steps": [
            { "type": "message", "text": "Se deschide sesiunea extinsă și se cere accesul securizat pe modulul de contact. Continui?" },
            { "type": "session", "value": 3 },
            { "type": "security", "value": 57 },
            { "type": "read", "did": "0xF190", "optional": true }
          ]
        }
        """;
    public const string DtcDefs = """
        // ȘABLON descrieri coduri OEM — copiază fără "_" în nume.
        // Cheie: "P0401" (orice sub-tip) sau "P0401-00" (cod + octet tip defect). Are prioritate față de lista generică.
        {
          "brand": "Mercedes-Benz",
          "codes": {
            "P0401": "Exemplu: debit EGR insuficient",
            "U0100-87": "Exemplu: lipsă mesaje de la calculatorul motor"
          }
        }
        """;

    public const string EcuNames = """
        // ȘABLON nume calculatoare — copiază fără "_" în nume, sau folosește „Salvează numele” în aplicație
        // (scrie automat în nume_<marcă>.json). Cheie: adresa așa cum apare în coloana „Adresă”.
        {
          "brand": "Mercedes-Benz",
          "ecus": {
            "0x7E0/0x7E8": "Exemplu: CDI – motor",
            "0x7E1/0x7E9": "Exemplu: VGS – cutie de viteze"
          }
        }
        """;

    public const string Readme = """
        BEAR DoIP — date editabile
        ==========================
        proceduri\     proceduri service (JSON). Vezi _SABLON_procedura.json.
        valori\        DID-uri OEM pentru Valori reale. Vezi _SABLON_valori.json.
        coduri\        descrieri coduri de eroare OEM. Vezi _SABLON_coduri.json.
        calculatoare\  nume calculatoare per adresă (CDI, VGS, ESP…). Vezi _SABLON_calculatoare.json.
        rapoarte\      rapoartele generate (HTML — se deschid în browser, Ctrl+P → Salvare PDF).
        inregistrari\  înregistrări valori reale (CSV) și trace UDS (TXT).

        Fișierele care încep cu "_" sunt șabloane și sunt ignorate.
        După ce modifici un fișier, apasă „Reîncarcă” în ecranul respectiv.
        """;
}
