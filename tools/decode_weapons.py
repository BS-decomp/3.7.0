#!/usr/bin/env python3
"""Decode the weapon table out of the client's GameSettings.asset.

The asset is a Unity YAML export where every gameplay number is wrapped in a
CodeStage Anti-Cheat Toolkit "Obscured" type. The wrappers are plain XOR:

    ObscuredInt   : value = hiddenValue ^ currentCryptoKey
    ObscuredBool  : value = (hiddenValue ^ currentCryptoKey) == 213
    ObscuredFloat : value = float32(le_bytes(hiddenValue) ^ currentCryptoKey)
    ObscuredString: UTF-16LE chars, char[i] ^ key[i % len(key)]

Byte arrays are serialized by Unity as a lowercase hex string in memory order,
so for a float the hex "2a49cf3d" is the little-endian int 0x3d... — exactly
what ObscuredFloat.hiddenValue holds (see ObscuredFloat.cs:75-93, 126-136).

Usage:
    python3 tools/decode_weapons.py                 # JSON to stdout
    python3 tools/decode_weapons.py --json out.json
    python3 tools/decode_weapons.py --write-cs      # server/Weapons.g.cs
    python3 tools/decode_weapons.py --check         # only verify the AK row

No third-party packages: this must run on the phone.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import struct
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSET = os.path.join(REPO, "client", "Assets", "Resources", "others", "GameSettings.asset")
CS_OUT = os.path.join(REPO, "server", "Weapons.g.cs")

# WeaponTypeList in the client: Knife = 1, Pistol = 2, Rifle = 3.
CLASS_NAMES = {1: "Knife", 2: "Pistol", 3: "Rifle"}
# Slots the server owns: 0 melee, 1 pistol, 2 primary.
SLOT_CLASS = {0: "Knife", 1: "Pistol", 2: "Rifle"}

OBSCURED_SCALARS = {
    "WeaponID", "FaceDamage", "BodyDamage", "HandDamage", "LegDamage",
    "FireBullets", "Ammo", "MaxAmmo", "RifleScopeSize",
}
OBSCURED_FLOATS = {
    "FireRate", "Accuracy", "FireAccuracy", "ReloadTime", "Distance", "Mass",
    "RifleScopeSensitivity", "RifleScopeRecoil", "RifleScopeAccuracy",
}
OBSCURED_BOOLS = {"WeaponLock", "WeaponFire", "WeaponSecret", "RifleScope"}

PLAIN = {"Weapon", "WeaponAnim", "FireSound", "ReloadSound"}

PROP_RE = re.compile(r"^      ([A-Za-z]+): ?(.*)$")
FIELD_BLOCK_RE = re.compile(r"^    ([A-Za-z0-9_]+):\s*$")
FIELD_SCALAR_RE = re.compile(r"^    ([A-Za-z0-9_]+):\s*(.+?)\s*$")
ITEM_RE = re.compile(r"^  - ([A-Za-z0-9_]+):")
TOP_KEY_RE = re.compile(r"^  [A-Za-z][A-Za-z0-9_]*:")


def decrypt_int(hidden: int, key: int) -> int:
    # ObscuredInt.Decrypt: key 0 means "use the static default key".
    return hidden ^ key


def decrypt_float(hex_value: str, key: int) -> float:
    raw = bytes.fromhex(hex_value)
    if len(raw) != 4:
        raise ValueError(f"float hiddenValue is {len(raw)} bytes, expected 4: {hex_value!r}")
    packed = struct.unpack("<I", raw)[0] ^ (key & 0xFFFFFFFF)
    return struct.unpack("<f", struct.pack("<I", packed))[0]


def decrypt_bool(hidden: int, key: int) -> bool:
    # ObscuredBool.Encrypt: true -> 213 ^ key, false -> 181 ^ key.
    value = hidden ^ key
    if value == 213:
        return True
    if value == 181:
        return False
    raise ValueError(f"bool hiddenValue decrypts to {value}, expected 181/213")


def decrypt_string(hex_value: str, key: str) -> str:
    raw = bytes.fromhex(hex_value)
    if len(raw) % 2:
        raise ValueError(f"string hiddenValue has odd byte count: {hex_value!r}")
    chars = [raw[i] | (raw[i + 1] << 8) for i in range(0, len(raw), 2)]
    if not key:
        raise ValueError("ObscuredString without a crypto key")
    return "".join(chr(c ^ ord(key[i % len(key)])) for i, c in enumerate(chars))


def parse_weapons(path: str) -> list[dict]:
    with open(path, "r", encoding="utf-8") as fh:
        lines = fh.read().splitlines()

    start = None
    for i, line in enumerate(lines):
        if line.rstrip() == "  Weapons:":
            start = i + 1
            break
    if start is None:
        raise SystemExit(f"no '  Weapons:' list in {path}")

    # The weapons list runs until the next top-level serialized field.
    end = len(lines)
    for i in range(start, len(lines)):
        if TOP_KEY_RE.match(lines[i]) and not ITEM_RE.match(lines[i]):
            end = i
            break

    weapons: list[dict] = []
    cur: dict | None = None
    field: str | None = None
    block: dict[str, str] = {}
    i = start
    while i < end:
        line = lines[i]
        if not line.strip():
            i += 1
            continue

        m = ITEM_RE.match(line)
        if m:
            if cur is not None:
                weapons.append(cur)
            cur = {}
            field = m.group(1)
            block = {}
            i += 1
            # The first field may itself open a block (WeaponID:).
            if line.rstrip().endswith(":"):
                while i < end:
                    pm = PROP_RE.match(lines[i])
                    if not pm:
                        break
                    block[pm.group(1)] = pm.group(2)
                    i += 1
                apply_block(cur, field, block)
                field = None
            else:
                cur[field] = line.split(":", 1)[1].strip()
                field = None
            continue

        bm = FIELD_BLOCK_RE.match(line)
        if bm and cur is not None:
            field = bm.group(1)
            block = {}
            i += 1
            while i < end:
                pm = PROP_RE.match(lines[i])
                if not pm:
                    break
                block[pm.group(1)] = pm.group(2)
                i += 1
            apply_block(cur, field, block)
            field = None
            continue

        sm = FIELD_SCALAR_RE.match(line)
        if sm and cur is not None:
            name, value = sm.group(1), sm.group(2)
            if value.startswith("{fileID:"):
                g = re.search(r"guid: ([0-9a-fA-F]+)", value)
                cur[name] = g.group(1) if g else value
            else:
                cur[name] = value
            i += 1
            continue

        i += 1

    if cur is not None:
        weapons.append(cur)

    return [normalize(w) for w in weapons]


def field_block(block: dict[str, str], name: str) -> tuple[str, str]:
    key = block.get("currentCryptoKey", "0")
    hidden = block.get("hiddenValue", "")
    if hidden == "":
        raise ValueError(f"{name}: empty hiddenValue")
    return key, hidden


def apply_block(cur: dict, name: str, block: dict[str, str]) -> None:
    key_s, hidden = field_block(block, name)
    if name in OBSCURED_SCALARS:
        cur[name] = decrypt_int(int(hidden, 10), int(key_s, 10))
    elif name in OBSCURED_FLOATS:
        cur[name] = decrypt_float(hidden, int(key_s, 10))
    elif name in OBSCURED_BOOLS:
        cur[name] = decrypt_bool(int(hidden, 10), int(key_s, 10))
    elif name == "WeaponName":
        cur[name] = decrypt_string(hidden, key_s if key_s not in ("", "0") else "")
    else:
        # Unknown obscured field: keep the raw block so nothing is silently
        # invented. The generator ignores unknown fields.
        cur.setdefault("_raw", {})[name] = block


def normalize(raw: dict) -> dict:
    def f(name: str, default: float | None = None) -> float:
        if name not in raw:
            if default is None:
                raise KeyError(f"weapon {raw.get('WeaponID')} is missing {name}")
            return default
        return float(raw[name])

    def i(name: str, default: int | None = None) -> int:
        if name not in raw:
            if default is None:
                raise KeyError(f"weapon {raw.get('WeaponID')} is missing {name}")
            return default
        return int(raw[name])

    weapon_id = i("WeaponID")
    cls = CLASS_NAMES[i("Weapon")]
    name = raw.get("WeaponName", f"weapon-{weapon_id}")
    return {
        "id": weapon_id,
        "name": name,
        "class": cls,
        "prefab": raw.get("TpsPrefab", ""),
        "face": i("FaceDamage"),
        "body": i("BodyDamage"),
        "hand": i("HandDamage"),
        "leg": i("LegDamage"),
        "fireRate": round(f("FireRate"), 6),
        "accuracy": round(f("Accuracy"), 6),
        "fireAccuracy": round(f("FireAccuracy"), 6),
        "bullets": i("FireBullets"),
        "reloadTime": round(f("ReloadTime"), 6),
        "mag": i("Ammo"),
        "reserve": i("MaxAmmo"),
        "distance": round(f("Distance"), 6),
        "mass": round(f("Mass"), 6),
        "scope": bool(raw.get("RifleScope", False)),
        "scopeSize": i("RifleScopeSize", 10),
        "scopeSensitivity": round(f("RifleScopeSensitivity", 0.1), 6),
        "scopeRecoil": round(f("RifleScopeRecoil", 0.0), 6),
        "scopeAccuracy": round(f("RifleScopeAccuracy", 0.0), 6),
        "fire": bool(raw.get("WeaponFire", True)),
        "secret": bool(raw.get("WeaponSecret", False)),
        "lock": bool(raw.get("WeaponLock", False)),
        "fireSound": int(raw.get("FireSound", 0)),
        "reloadSound": int(raw.get("ReloadSound", 0)),
    }


# Known-good AK-47 row from the earlier research, used as a hard guard: if the
# decoder drifts, every generated number would be wrong, so stop instead.
#
# Distance: the research note said 81.5, but the shipped data says 80.0. Both
# the YAML export and the 608 APK binary were checked byte for byte
# (assets/bin/Data/41423c2194d446345b9ab1305d196af7, offset 28096:
# key 0x000385E7, hidden bytes e7 85 a3 42 -> 0x42A00000 = 80.0), and 81.5
# (0x42A30000) appears nowhere in the client. 80.0 is therefore the real value
# and the note was off by 1.5; everything else in the reference matches exactly.
AK_REFERENCE = {
    "id": 1, "name": "AK-47", "class": "Rifle",
    "fireRate": 0.1, "reloadTime": 2.0, "fireAccuracy": 12.0,
    "distance": 80.0, "face": 70, "body": 44, "hand": 30, "leg": 26,
}


def check(weapons: list[dict]) -> bool:
    by_id = {w["id"]: w for w in weapons}
    ak = by_id.get(AK_REFERENCE["id"])
    if ak is None:
        print("CHECK FAILED: weapon id 1 (AK-47) not present", file=sys.stderr)
        return False
    ok = True
    for key, expected in AK_REFERENCE.items():
        got = ak.get(key)
        same = got == expected
        if isinstance(expected, float) and isinstance(got, (int, float)):
            same = abs(float(got) - expected) < 1e-6
        if not same:
            ok = False
            print(f"CHECK FAILED: AK {key}: expected {expected!r}, decoded {got!r}", file=sys.stderr)
    ids = sorted(by_id)
    expected_ids = list(range(1, 39))
    if ids != expected_ids:
        ok = False
        print(f"CHECK FAILED: ids are {ids}", file=sys.stderr)
    if ok:
        print(f"OK: {len(weapons)} weapons, AK-47 matches the reference "
              f"(FireRate {ak['fireRate']}, Reload {ak['reloadTime']}, "
              f"FireAccuracy {ak['fireAccuracy']}, Distance {ak['distance']}, "
              f"zones {ak['face']}/{ak['body']}/{ak['hand']}/{ak['leg']})",
              file=sys.stderr)
    return ok


def cs_float(v: float) -> str:
    text = repr(float(v))
    if text.endswith(".0"):
        text = text[:-2] + ".0f"
    elif "e" in text or "E" in text:
        text = format(float(v), ".9g")
        if "." not in text and "e" not in text:
            text += ".0"
        text += "f"
    else:
        text += "f"
    return text


def emit_cs(weapons: list[dict]) -> str:
    out: list[str] = []
    out.append("// <auto-generated>")
    out.append("// Сгенерировано tools/decode_weapons.py, не править руками.")
    out.append("// Источник: client/Assets/Resources/others/GameSettings.asset (Obscured-типы, XOR).")
    out.append("// Перегенерировать: python3 tools/decode_weapons.py --write-cs")
    out.append("// </auto-generated>")
    out.append("")
    out.append("namespace VlalStrike.Server;")
    out.append("")
    out.append("public enum WeaponClass : byte")
    out.append("{")
    out.append("    Knife = 1,")
    out.append("    Pistol = 2,")
    out.append("    Rifle = 3")
    out.append("}")
    out.append("")
    out.append("/// <summary>One row of the client weapon table, decoded 1:1.</summary>")
    out.append("public readonly struct WeaponInfo")
    out.append("{")
    out.append("    public readonly int Id;")
    out.append("    public readonly string Name;")
    out.append("    public readonly WeaponClass Class;")
    out.append("    /// <summary>Magazine size (client Ammo). 0 for weapons without ammo.</summary>")
    out.append("    public readonly int Mag;")
    out.append("    /// <summary>Client MaxAmmo: spare rounds carried besides the loaded magazine.")
    out.append("    /// Total rounds on a full loadout = Mag + Reserve (AK: 30 + 90 = four mags).</summary>")
    out.append("    public readonly int Reserve;")
    out.append("    public readonly float ReloadTime;")
    out.append("    /// <summary>Seconds between shots (client FireRate).</summary>")
    out.append("    public readonly float Interval;")
    out.append("    public readonly float Distance;")
    out.append("    public readonly int DamageFace;")
    out.append("    public readonly int DamageBody;")
    out.append("    public readonly int DamageHand;")
    out.append("    public readonly int DamageLeg;")
    out.append("    /// <summary>Client Accuracy: base crosshair state when the gun is drawn.</summary>")
    out.append("    public readonly float Accuracy;")
    out.append("    /// <summary>Client FireAccuracy: crosshair growth per shot.</summary>")
    out.append("    public readonly float FireAccuracy;")
    out.append("    /// <summary>Client FireBullets: pellets per trigger pull (shotguns).</summary>")
    out.append("    public readonly int Bullets;")
    out.append("    /// <summary>Client Mass: movement speed modifier.</summary>")
    out.append("    public readonly float Mass;")
    out.append("    public readonly bool Scope;")
    out.append("    public readonly int ScopeSize;")
    out.append("    public readonly float ScopeSensitivity;")
    out.append("    public readonly float ScopeRecoil;")
    out.append("    public readonly float ScopeAccuracy;")
    out.append("")
    out.append("    /// <summary>True for firearms; knives never spend ammo (client KnifeWeapon).</summary>")
    out.append("    public bool UsesAmmo => Class != WeaponClass.Knife && Mag > 0;")
    out.append("")
    out.append("    public WeaponInfo(int id, string name, WeaponClass cls, int mag, int reserve,")
    out.append("        float reloadTime, float interval, float distance, int face, int body, int hand, int leg,")
    out.append("        float accuracy, float fireAccuracy, int bullets, float mass,")
    out.append("        bool scope, int scopeSize, float scopeSensitivity, float scopeRecoil, float scopeAccuracy)")
    out.append("    {")
    out.append("        Id = id; Name = name; Class = cls; Mag = mag; Reserve = reserve;")
    out.append("        ReloadTime = reloadTime; Interval = interval; Distance = distance;")
    out.append("        DamageFace = face; DamageBody = body; DamageHand = hand; DamageLeg = leg;")
    out.append("        Accuracy = accuracy; FireAccuracy = fireAccuracy; Bullets = bullets; Mass = mass;")
    out.append("        Scope = scope; ScopeSize = scopeSize; ScopeSensitivity = scopeSensitivity;")
    out.append("        ScopeRecoil = scopeRecoil; ScopeAccuracy = scopeAccuracy;")
    out.append("    }")
    out.append("}")
    out.append("")
    out.append("public static class Weapons")
    out.append("{")
    out.append(f"    // {len(weapons)} weapons, ids {min(w['id'] for w in weapons)}..{max(w['id'] for w in weapons)}.")
    out.append("    public static readonly WeaponInfo[] All =")
    out.append("    {")
    for w in weapons:
        line = (
            '        new({id}, "{name}", WeaponClass.{cls}, {mag}, {reserve}, {rt}, {iv}, {dist}, '
            '{face}, {body}, {hand}, {leg}, {acc}, {facc}, {bul}, {mass}, {scope}, {ssize}, '
            '{ssens}, {srecoil}, {sacc}),'
        ).format(
            id=w["id"], name=w["name"].replace('"', '\\"'), cls=w["class"],
            mag=w["mag"], reserve=w["reserve"],
            rt=cs_float(w["reloadTime"]), iv=cs_float(w["fireRate"]), dist=cs_float(w["distance"]),
            face=w["face"], body=w["body"], hand=w["hand"], leg=w["leg"],
            acc=cs_float(w["accuracy"]), facc=cs_float(w["fireAccuracy"]),
            bul=w["bullets"], mass=cs_float(w["mass"]),
            scope="true" if w["scope"] else "false", ssize=w["scopeSize"],
            ssens=cs_float(w["scopeSensitivity"]), srecoil=cs_float(w["scopeRecoil"]),
            sacc=cs_float(w["scopeAccuracy"]),
        )
        out.append(line)
    out.append("    };")
    out.append("")
    out.append("    private static readonly WeaponInfo[] ById = BuildIndex();")
    out.append("")
    out.append("    private static WeaponInfo[] BuildIndex()")
    out.append("    {")
    out.append("        WeaponInfo[] index = new WeaponInfo[256];")
    out.append("        foreach (WeaponInfo w in All)")
    out.append("            if (w.Id > 0 && w.Id < index.Length) index[w.Id] = w;")
    out.append("        return index;")
    out.append("    }")
    out.append("")
    out.append("    /// <summary>Row for a weapon id, or false when the id is not in the table.</summary>")
    out.append("    public static bool TryGet(int weaponId, out WeaponInfo info)")
    out.append("    {")
    out.append("        if (weaponId > 0 && weaponId < ById.Length && ById[weaponId].Id == weaponId)")
    out.append("        {")
    out.append("            info = ById[weaponId];")
    out.append("            return true;")
    out.append("        }")
    out.append("        info = default;")
    out.append("        return false;")
    out.append("    }")
    out.append("")
    out.append("    /// <summary>True when the id exists and belongs to the given slot's class.</summary>")
    out.append("    public static bool FitsSlot(int weaponId, int slot, out WeaponInfo info)")
    out.append("    {")
    out.append("        if (!TryGet(weaponId, out info)) return false;")
    out.append("        WeaponClass expected = slot switch")
    out.append("        {")
    out.append("            0 => WeaponClass.Knife,")
    out.append("            1 => WeaponClass.Pistol,")
    out.append("            2 => WeaponClass.Rifle,")
    out.append("            _ => (WeaponClass)0")
    out.append("        };")
    out.append("        return expected != 0 && info.Class == expected;")
    out.append("    }")
    out.append("}")
    out.append("")
    return "\n".join(out)


def main(argv: list[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--asset", default=ASSET, help="path to GameSettings.asset")
    ap.add_argument("--json", help="write JSON to this file (default: stdout)")
    ap.add_argument("--write-cs", action="store_true", help=f"write {CS_OUT}")
    ap.add_argument("--check", action="store_true", help="only run the AK sanity check")
    args = ap.parse_args(argv)

    weapons = parse_weapons(args.asset)
    ok = check(weapons)

    if args.check:
        return 0 if ok else 1
    if not ok:
        print("refusing to emit data from a decoder that does not reproduce AK-47", file=sys.stderr)
        return 1

    if args.write_cs:
        with open(CS_OUT, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(emit_cs(weapons))
        print(f"wrote {CS_OUT} ({len(weapons)} weapons)", file=sys.stderr)

    payload = json.dumps(weapons, ensure_ascii=False, indent=2)
    if args.json:
        with open(args.json, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(payload + "\n")
        print(f"wrote {args.json}", file=sys.stderr)
    elif not args.write_cs:
        print(payload)
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
