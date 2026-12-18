namespace BearDoIP.Core;

/// <summary>Procedure templates that address ECUs by role instead of fixed addresses.</summary>
internal static class ProceduresExtra
{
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
            { "type": "session", "value": 3, "ecu": "role:Contact / imobilizator", "optional": true },
            { "type": "security", "value": 57, "ecu": "role:Contact / imobilizator", "optional": true },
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
            { "type": "session", "value": 3, "ecu": "role:Contact / imobilizator", "optional": true },
            { "type": "security", "value": 57, "ecu": "role:Contact / imobilizator", "optional": true },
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
          "WriteIfMissing(Path.Combine(Procedures, "protocol_test_complet.json"), ProceduresExtra.Protocol);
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
public const string Protocol = """
        {
          "id": "protocol_test_complet",
          "title": "Protocol de test: scanare, DID, deblocare, export",
          "category": "Protocol",
          "brand": "Mercedes-Benz",
          "level": 2,
          "validated": false,
          "ecu": "ask",
          "description": "Rulează tot lanțul dintr-un buton: scanare topologie, DID pe contact, deblocare EZS, DID pe uși. Jurnalul și CSV-urile se scriu automat în Documents\\BearDoIP\\inregistrari.",
          "preconditions": [ "Motor oprit", "Contact pus", "Xentry închis", "O ușă deschisă" ],
          "steps": [
            { "type": "message", "text": "Se rulează protocolul complet de test. Contact pus, motor oprit. Continui?" },
            { "type": "scan" },
            { "type": "session", "value": 3, "ecu": "role:Contact / imobilizator", "optional": true },
            { "type": "didscan", "data": "F180-F1FF", "ecu": "role:Contact / imobilizator", "optional": true },
            { "type": "security", "value": 57, "ecu": "role:Contact / imobilizator", "optional": true },
            { "type": "didscan", "data": "F180-F1FF", "ecu": "role:Ușă față stânga", "optional": true },
            { "type": "didscan", "data": "0200-02FF", "ecu": "role:Ușă față stânga", "optional": true },
            { "type": "didscan", "data": "F180-F1FF", "ecu": "role:Ușă față dreapta", "optional": true },
            { "type": "didscan", "data": "0200-02FF", "ecu": "role:Ușă față dreapta", "optional": true }
          ]
        }
        """;
    }
