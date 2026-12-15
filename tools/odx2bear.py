#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""odx2bear — transformă ODX/PDX în JSON-urile citite de BearDoIP.

Produce:
  valori/mb-<adresa>.json   parametri de valori reale (Documents\\BearDoIP\\valori)
  coduri/mb-coduri.json     descrieri DTC (Documents\\BearDoIP\\coduri)
  adrese.txt                nume ECU -> id CAN de cerere/răspuns

Utilizare:
  python odx2bear.py --input "C:\\...\\PKW_COMMON\\dbr" --out ".\iesire"
  python odx2bear.py --input fisier.odx-d --out ".\iesire"
"""
import argparse
import json
import os
import sys

import odxtools
from odxtools import load_file, load_pdx_file


def load_any(path):
    if path.lower().endswith(".pdx"):
        return load_pdx_file(path)
    return load_file(path)


def collect_files(root):
    out = []
    for dirpath, _, names in os.walk(root):
        for n in names:
            if n.lower().endswith((".odx-d", ".odx-c", ".odx-cs", ".pdx", ".odx")):
                out.append(os.path.join(dirpath, n))
    return out


def coded_at(service, position):
    """Valoarea constantă de la poziția dată din cerere (SID sau octet de DID)."""
    try:
        for p in service.request.parameters:
            if getattr(p, "byte_position", None) == position and \
               getattr(p, "parameter_type", "") == "CODED-CONST":
                v = getattr(p, "coded_value", None)
                if isinstance(v, int):
                    return v
    except Exception:
        pass
    return None


def sid_of(service):
    return coded_at(service, 0)


def did_of(service):
    hi = coded_at(service, 1)
    lo = coded_at(service, 2)
    if hi is not None and lo is not None:
        return (hi << 8) | lo
    one = coded_at(service, 1)
    if one is not None and one > 0xFF:
        return one
    return None


def param_meta(param):
    """Scoate unitate, scală, offset și poziția dacă există."""
    dop = getattr(param, "dop", None)
    if dop is None:
        return None
    unit = getattr(dop, "unit", None) or getattr(dop, "unit_ref", "") or ""
    scale, offset = 1.0, 0.0
    cm = getattr(dop, "compu_method", None)
    if cm is not None:
        scale = float(getattr(cm, "factor", 1) or 1)
        den = float(getattr(cm, "denominator", 1) or 1)
        if den:
            scale /= den
        offset = float(getattr(cm, "offset", 0) or 0)
    pos = getattr(param, "byte_position", None)
    bits = getattr(param, "bit_length", None)
    if pos is None or not bits or bits % 8:
        return None
    return {
        "start": int(pos),
        "len": int(bits // 8),
        "scale": scale,
        "offset": offset,
        "unit": str(unit or ""),
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--input", required=True, help="director sau fișier ODX/PDX")
    ap.add_argument("--out", required=True, help="director de ieșire")
    ap.add_argument("--ecu", default="", help="filtru pe numele ECU (subșir)")
    ap.add_argument("--brand", default="Mercedes-Benz")
    args = ap.parse_args()

    odxtools.exceptions.strict_mode = False
    paths = collect_files(args.input) if os.path.isdir(args.input) else [args.input]
    if not paths:
        sys.exit("Niciun fișier ODX/PDX găsit.")

    os.makedirs(os.path.join(args.out, "valori"), exist_ok=True)
    os.makedirs(os.path.join(args.out, "coduri"), exist_ok=True)
    adrese, coduri, total_val, total_dtc, erori = [], {}, 0, 0, 0

    for path in paths:
        try:
            db = load_any(path)
        except Exception as ex:
            print(f"[!] {os.path.basename(path)}: {ex}")
            erori += 1
            continue

        for name, ecu in db.ecus.items():
            if args.ecu and args.ecu.lower() not in name.lower():
                continue
            try:
                rx = ecu.get_can_receive_id()
                tx = ecu.get_can_send_id()
                adrese.append(f"{name}\t0x{rx:03X}\t0x{tx:03X}")
            except Exception:
                rx = None

            params = []
            for svc_name, svc in ecu.services.items():
                if sid_of(svc) != 0x22:
                    continue
                did = did_of(svc)
                if did is None:
                    continue
                for resp in svc.positive_responses:
                    for p in resp.parameters:
                        meta = param_meta(p)
                        if meta is None or meta["len"] < 1 or meta["len"] > 8:
                            continue
                        params.append({
                            "name": f"{svc_name} ({did:04X})",
                            "did": f"{did:04X}",
                            "start": meta["start"],
                            "len": meta["len"],
                            "scale": meta["scale"],
                            "offset": meta["offset"],
                            "unit": meta["unit"],
                            "format": "num",
                        })

            if params and rx is not None:
                fn = os.path.join(args.out, "valori", f"mb-0x{rx:02X}.json")
                with open(fn, "w", encoding="utf-8") as f:
                    json.dump({"brand": args.brand, "ecu": f"0x{rx:02X}", "params": params},
                              f, ensure_ascii=False, indent=2)
                total_val += len(params)

            for dtc_name, dtc in getattr(ecu, "dtcs", {}).items():
                raw = getattr(dtc, "dtc_id", None)
                if raw is None:
                    continue
                code = f"{raw:X}"
                text = getattr(dtc, "text", "") or dtc_name
                coduri[code] = text
                if len(code) >= 7:
                    coduri.setdefault(code[:5], text)
                total_dtc += 1

    with open(os.path.join(args.out, "coduri", "mb-coduri.json"), "w", encoding="utf-8") as f:
        json.dump({"brand": args.brand, "codes": coduri}, f, ensure_ascii=False, indent=2)
    with open(os.path.join(args.out, "adrese.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(sorted(set(adrese))))

    print(f"gata: {total_val} valori, {total_dtc} coduri, {len(set(adrese))} adrese, {erori} fișiere sărite")


if __name__ == "__main__":
    main()
