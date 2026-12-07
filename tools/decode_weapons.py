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
    python3 tools/decode_weapons.py --check         # only verify the AK row + shop tiers

Shop upgrades: every weapon also has a WeaponsShop[] entry whose "Upgrades" list
holds the three tiers the client can buy (WeaponManager.GetWeaponType copies the
whole tier over the base weapon). Tiers are absolute values, not deltas, and the
client stops at level 3. Seven weapons have "Upgrades: []" and keep their base
stats at every level; that is emitted explicitly, never filled with guesses.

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

# WeaponsShop entries are a separate top-level list, parallel to Weapons:
# the client indexes it as WeaponsShop[WeaponID - 1] (WeaponManager.GetWeaponType).
SHOP_ITEM_RE = re.compile(r"^    - ([A-Za-z0-9_]+):(.*)$")
SHOP_FIELD_RE = re.compile(r"^    ([A-Za-z0-9_]+):(.*)$")
UPG_FIELD_RE = re.compile(r"^      ([A-Za-z0-9_]+):(.*)$")
BLOCK_PROP_RE = re.compile(r"^        ([A-Za-z0-9_]+):\s*(.*)$")

# WeaponShopData.WeaponUpgrade: the exact fields the client copies over the base
# weapon in WeaponManager.GetWeaponType (lines 168-182). UpgradePrice/Money are
# shop pricing, not weapon behaviour, so they stay out of the server table.
#   Ammo -> magazine, MaxAmmo -> spare pool, FireRate -> seconds between shots.
UPGRADE_INT_FIELDS = (
    "FaceDamage", "BodyDamage", "HandDamage", "LegDamage", "Ammo", "MaxAmmo",
)
UPGRADE_FLOAT_FIELDS = ("FireRate", "Accuracy", "FireAccuracy", "Mass")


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


def list_bounds(lines: list[str], key: str, path: str) -> tuple[int, int]:
    """Return the [start, end) line range of a top-level list named ``key``."""
    start = None
    for i, line in enumerate(lines):
        if line.rstrip() == f"  {key}:":
            start = i + 1
            break
    if start is None:
        raise SystemExit(f"no '  {key}:' list in {path}")
    for i in range(start, len(lines)):
        if TOP_KEY_RE.match(lines[i]) and not ITEM_RE.match(lines[i]):
            return start, i
    return start, len(lines)


def parse_shop(path: str) -> list[list[dict]]:
    """Decode the per-weapon upgrade tiers out of WeaponsShop[].Upgrades.

    The client only ever reads Upgrades[level - 1] for level 1..3
    (WeaponManager.GetWeaponType + the "3 is max" check in mStoreWeapons),
    so the asset is expected to hold exactly 0 or 3 tiers per weapon. Empty
    tiers are serialized as ``Upgrades: []`` (7 weapons, all cosmetics).
    """
    with open(path, "r", encoding="utf-8") as fh:
        lines = fh.read().splitlines()
    start, end = list_bounds(lines, "WeaponsShop", path)

    entries = [i for i in range(start, end) if ITEM_RE.match(lines[i])]
    shops: list[list[dict]] = []
    for n, entry_start in enumerate(entries):
        entry_end = entries[n + 1] if n + 1 < len(entries) else end
        shops.append(parse_upgrades(lines, entry_start, entry_end))

    if len(entries) != len(shops):
        raise SystemExit(f"{path}: parsed {len(shops)} shop entries, found {len(entries)}")
    return shops


def parse_upgrades(lines: list[str], start: int, end: int) -> list[dict]:
    """Raw upgrade items of one shop entry: ``[{field: scalar | {key, hidden}}]``."""
    in_upgrades = False
    items: list[dict] = []
    cur: dict | None = None
    last: str | None = None
    for i in range(start, end):
        line = lines[i]
        if not in_upgrades:
            m = SHOP_FIELD_RE.match(line)
            if m and m.group(1) == "Upgrades":
                if m.group(2).strip() == "[]":
                    return []
                in_upgrades = True
            continue

        m = SHOP_ITEM_RE.match(line)
        if m:
            if cur is not None:
                items.append(cur)
            name, rest = m.group(1), m.group(2).strip()
            cur = {}
            last = None
            if rest == "":
                cur[name] = {}
                last = name
            else:
                cur[name] = rest
            continue

        # Any non-item field at 4 spaces (Skins:) closes the upgrade list.
        if SHOP_FIELD_RE.match(line):
            break

        f6 = UPG_FIELD_RE.match(line)
        if f6 and cur is not None:
            name, rest = f6.group(1), f6.group(2).strip()
            if rest == "":
                cur[name] = {}
                last = name
            else:
                cur[name] = rest
                last = None
            continue

        b = BLOCK_PROP_RE.match(line)
        if b and cur is not None and last is not None:
            cur[last][b.group(1)] = b.group(2).strip()

    if cur is not None:
        items.append(cur)
    return items


def decode_upgrade(item: dict, weapon: dict) -> dict:
    """Turn one raw upgrade item into plain numbers, or stop.

    Nothing is defaulted: an upgrade item missing a field is a decoder error,
    because guessing the client's C# field default would be an invention.
    """
    decoded: dict = {}
    for name in UPGRADE_INT_FIELDS + UPGRADE_FLOAT_FIELDS:
        block = item.get(name)
        if not isinstance(block, dict):
            raise SystemExit(
                f"weapon {weapon['id']} ({weapon['name']}): upgrade has no {name} block")
        key_s = block.get("currentCryptoKey", "0")
        hidden = block.get("hiddenValue", "")
        if hidden == "":
            raise SystemExit(
                f"weapon {weapon['id']} ({weapon['name']}): upgrade {name} has an empty hiddenValue")
        key = int(key_s, 10)
        if name in UPGRADE_INT_FIELDS:
            decoded[name] = int(hidden, 10) ^ key
        else:
            value = decrypt_float(hidden, key)
            if value != value or value in (float("inf"), float("-inf")):
                raise SystemExit(
                    f"weapon {weapon['id']} ({weapon['name']}): upgrade {name} is not finite")
            decoded[name] = round(value, 6)
    return decoded


def normalize_upgrade(raw: dict, weapon: dict) -> dict:
    """Client WeaponUpgrade -> the fields the server cares about."""
    return {
        "mag": raw["Ammo"],
        "reserve": raw["MaxAmmo"],
        "interval": raw["FireRate"],
        "accuracy": raw["Accuracy"],
        "fireAccuracy": raw["FireAccuracy"],
        "mass": raw["Mass"],
        "face": raw["FaceDamage"],
        "body": raw["BodyDamage"],
        "hand": raw["HandDamage"],
        "leg": raw["LegDamage"],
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


def check_upgrades(weapons: list[dict]) -> bool:
    """Hard guards for the shop tiers: shape, slice order and AK-47 L1..L3.

    All numbers below were read off GameSettings.asset (WeaponsShop[0].Upgrades,
    weapon id 1) and independently confirmed by the owner's in-game research
    (AK L3: 40-round magazine, 0.097 s, accuracy 2.2).
    """
    ok = True
    for idx, w in enumerate(weapons):
        if w["id"] != idx + 1:
            ok = False
            print(f"CHECK FAILED: shop entry {idx} maps to id {w['id']}, expected {idx + 1}",
                  file=sys.stderr)
        if len(w["upgrades"]) not in (0, 3):
            ok = False
            print(f"CHECK FAILED: {w['name']} has {len(w['upgrades'])} upgrade tiers, "
                  f"client only uses 1..3", file=sys.stderr)

    with_tiers = sum(1 for w in weapons if w["upgrades"])
    without = len(weapons) - with_tiers
    if (with_tiers, without) != (31, 7):
        ok = False
        print(f"CHECK FAILED: {with_tiers} weapons with tiers, {without} without; "
              f"the shipped asset has 31 and 7", file=sys.stderr)

    ak = weapons[0]["upgrades"] if weapons else []
    expected_ak = [
        {"mag": 33, "reserve": 100, "interval": 0.099, "accuracy": 2.4,
         "fireAccuracy": 12.0, "mass": 0.021, "face": 72, "body": 45, "hand": 30, "leg": 27},
        {"mag": 37, "reserve": 110, "interval": 0.098, "accuracy": 2.4,
         "fireAccuracy": 11.0, "mass": 0.021, "face": 73, "body": 45, "hand": 32, "leg": 27},
        {"mag": 40, "reserve": 120, "interval": 0.097, "accuracy": 2.2,
         "fireAccuracy": 10.0, "mass": 0.02, "face": 75, "body": 45, "hand": 32, "leg": 29},
    ]
    if ak != expected_ak:
        ok = False
        print(f"CHECK FAILED: AK-47 tiers decoded as {ak}", file=sys.stderr)

    if ok:
        print(f"OK: {with_tiers} weapons have 3 shop tiers, {without} have none, "
              f"AK-47 L3 = 40 rounds / 0.097 s / accuracy 2.2", file=sys.stderr)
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
    out.append("//   Weapons[]   -> база (Ammo, FireRate, Accuracy, урон по зонам, Mass, ...)")
    out.append("//   WeaponsShop[] -> по 3 апгрейда на оружие (WeaponManager.GetWeaponType: уровни 1..3)")
    out.append("// Перегенерировать: python3 tools/decode_weapons.py --write-cs")
    out.append("// </auto-generated>")
    out.append("")
    out.append("#nullable enable")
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
    out.append("/// <summary>One client shop tier (WeaponShopData.WeaponUpgrade).</summary>")
    out.append("/// <remarks>")
    out.append("/// The client does not add deltas: WeaponManager.GetWeaponType replaces each of")
    out.append("/// these values on the base weapon, so a tier is a complete stat line. Values")
    out.append("/// that a tier does not carry (ReloadTime, Distance, FireBullets, scope) stay")
    out.append("/// from the base row. Prices (UpgradePrice/Money) are shop data, not combat.")
    out.append("/// </remarks>")
    out.append("public readonly struct WeaponUpgrade")
    out.append("{")
    out.append("    /// <summary>Magazine size after the upgrade (client Ammo).</summary>")
    out.append("    public readonly int Mag;")
    out.append("    /// <summary>Spare rounds carried besides the magazine (client MaxAmmo; -1 = none).</summary>")
    out.append("    public readonly int Reserve;")
    out.append("    /// <summary>Seconds between shots (client FireRate).</summary>")
    out.append("    public readonly float Interval;")
    out.append("    /// <summary>Client Accuracy: smaller is tighter.</summary>")
    out.append("    public readonly float Accuracy;")
    out.append("    /// <summary>Client FireAccuracy: crosshair growth per shot, smaller is tighter.</summary>")
    out.append("    public readonly float FireAccuracy;")
    out.append("    /// <summary>Client Mass: movement speed modifier.</summary>")
    out.append("    public readonly float Mass;")
    out.append("    public readonly int DamageFace;")
    out.append("    public readonly int DamageBody;")
    out.append("    public readonly int DamageHand;")
    out.append("    public readonly int DamageLeg;")
    out.append("")
    out.append("    public WeaponUpgrade(int mag, int reserve, float interval, float accuracy,")
    out.append("        float fireAccuracy, float mass, int face, int body, int hand, int leg)")
    out.append("    {")
    out.append("        Mag = mag; Reserve = reserve; Interval = interval;")
    out.append("        Accuracy = accuracy; FireAccuracy = fireAccuracy; Mass = mass;")
    out.append("        DamageFace = face; DamageBody = body; DamageHand = hand; DamageLeg = leg;")
    out.append("    }")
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
    out.append("    /// <summary>Client shop tiers: level 1..MaxLevel = Upgrades[0..MaxLevel-1].")
    out.append("    /// Empty for the 7 weapons whose shop entry is serialized as \"Upgrades: []\".")
    out.append("    /// The client UI stops upgrading at level 3 (mStoreWeapons) and never reads")
    out.append("    /// past Upgrades[2].</summary>")
    out.append("    public readonly WeaponUpgrade[] Upgrades;")
    out.append("")
    out.append("    /// <summary>True for firearms; knives never spend ammo (client KnifeWeapon).</summary>")
    out.append("    public bool UsesAmmo => Class != WeaponClass.Knife && Mag > 0;")
    out.append("")
    out.append("    /// <summary>Highest shop tier in the client data: 0 or 3.</summary>")
    out.append("    public int MaxLevel => Upgrades?.Length ?? 0;")
    out.append("")
    out.append("    public bool HasUpgrades => MaxLevel > 0;")
    out.append("")
    out.append("    public WeaponInfo(int id, string name, WeaponClass cls, int mag, int reserve,")
    out.append("        float reloadTime, float interval, float distance, int face, int body, int hand, int leg,")
    out.append("        float accuracy, float fireAccuracy, int bullets, float mass,")
    out.append("        bool scope, int scopeSize, float scopeSensitivity, float scopeRecoil, float scopeAccuracy,")
    out.append("        WeaponUpgrade[]? upgrades = null)")
    out.append("    {")
    out.append("        Id = id; Name = name; Class = cls; Mag = mag; Reserve = reserve;")
    out.append("        ReloadTime = reloadTime; Interval = interval; Distance = distance;")
    out.append("        DamageFace = face; DamageBody = body; DamageHand = hand; DamageLeg = leg;")
    out.append("        Accuracy = accuracy; FireAccuracy = fireAccuracy; Bullets = bullets; Mass = mass;")
    out.append("        Scope = scope; ScopeSize = scopeSize; ScopeSensitivity = scopeSensitivity;")
    out.append("        ScopeRecoil = scopeRecoil; ScopeAccuracy = scopeAccuracy;")
    out.append("        Upgrades = upgrades ?? System.Array.Empty<WeaponUpgrade>();")
    out.append("    }")
    out.append("")
    out.append("    /// <summary>Same row with the client shop tiers attached (table builder).</summary>")
    out.append("    public WeaponInfo WithUpgrades(WeaponUpgrade[] upgrades) =>")
    out.append("        new(Id, Name, Class, Mag, Reserve, ReloadTime, Interval, Distance,")
    out.append("            DamageFace, DamageBody, DamageHand, DamageLeg, Accuracy, FireAccuracy,")
    out.append("            Bullets, Mass, Scope, ScopeSize, ScopeSensitivity, ScopeRecoil, ScopeAccuracy,")
    out.append("            upgrades);")
    out.append("")
    out.append("    /// <summary>One tier applied on top of this row: everything the client copies")
    out.append("    /// in WeaponManager.GetWeaponType changes, the rest stays.</summary>")
    out.append("    public WeaponInfo WithUpgrade(WeaponUpgrade u) =>")
    out.append("        new(Id, Name, Class, u.Mag, u.Reserve, ReloadTime, u.Interval, Distance,")
    out.append("            u.DamageFace, u.DamageBody, u.DamageHand, u.DamageLeg, u.Accuracy,")
    out.append("            u.FireAccuracy, Bullets, u.Mass, Scope, ScopeSize, ScopeSensitivity,")
    out.append("            ScopeRecoil, ScopeAccuracy, Upgrades);")
    out.append("")
    out.append("    /// <summary>Row as the client plays it at a shop level: 0 is the base row,")
    out.append("    /// 1..MaxLevel is that tier. A level above MaxLevel is clamped to the last")
    out.append("    /// tier, and a weapon without tiers always stays at base.</summary>")
    out.append("    public WeaponInfo AtLevel(int level)")
    out.append("    {")
    out.append("        if (level <= 0 || MaxLevel == 0) return this;")
    out.append("        int index = level > MaxLevel ? MaxLevel - 1 : level - 1;")
    out.append("        return WithUpgrade(Upgrades[index]);")
    out.append("    }")
    out.append("}")
    out.append("")
    out.append("public static class Weapons")
    out.append("{")
    out.append(f"    // Client shop tiers, one array per weapon, in table order (= WeaponID - 1):")
    out.append(f"    // {sum(1 for w in weapons if w['upgrades'])} weapons x 3 tiers, "
               f"{sum(1 for w in weapons if not w['upgrades'])} weapons with none.")
    out.append("    private static readonly WeaponUpgrade[][] Tiers =")
    out.append("    {")
    for w in weapons:
        tiers = w["upgrades"]
        if not tiers:
            out.append(f'        System.Array.Empty<WeaponUpgrade>(),   // {w["id"]} {w["name"]}: client "Upgrades: []"')
            continue
        out.append(f'        new WeaponUpgrade[]   // {w["id"]} {w["name"]}')
        out.append("        {")
        for u in tiers:
            out.append(
                "            new({mag}, {reserve}, {iv}, {acc}, {facc}, {mass}, {face}, {body}, {hand}, {leg}),"
                .format(
                    mag=u["mag"], reserve=u["reserve"], iv=cs_float(u["interval"]),
                    acc=cs_float(u["accuracy"]), facc=cs_float(u["fireAccuracy"]),
                    mass=cs_float(u["mass"]), face=u["face"], body=u["body"],
                    hand=u["hand"], leg=u["leg"],
                )
            )
        out.append("        },")
    out.append("    };")
    out.append("")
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
    out.append("    private static readonly WeaponInfo[] ById;")
    out.append("")
    out.append("    static Weapons()")
    out.append("    {")
    out.append("        for (int i = 0; i < All.Length; i++)")
    out.append("            All[i] = All[i].WithUpgrades(Tiers[i]);")
    out.append("        ById = BuildIndex();")
    out.append("    }")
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
    out.append("    /// <summary>Row for a weapon id at a shop level (0 = base, 1..3 = tier).</summary>")
    out.append("    public static bool TryGet(int weaponId, int level, out WeaponInfo info)")
    out.append("    {")
    out.append("        if (!TryGet(weaponId, out info)) return false;")
    out.append("        info = info.AtLevel(level);")
    out.append("        return true;")
    out.append("    }")
    out.append("")
    out.append("    /// <summary>Same as TryGet(id, level) for callers that already validated the id.</summary>")
    out.append("    public static WeaponInfo For(int weaponId, int level)")
    out.append("    {")
    out.append("        if (!TryGet(weaponId, out WeaponInfo info))")
    out.append("            throw new System.ArgumentOutOfRangeException(nameof(weaponId), weaponId,")
    out.append("                \"weapon id is not in the client table\");")
    out.append("        return info.AtLevel(level);")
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
    shops = parse_shop(args.asset)
    if len(shops) != len(weapons):
        print(f"refusing to emit: {len(shops)} shop entries for {len(weapons)} weapons",
              file=sys.stderr)
        return 1
    for weapon, raw_tiers in zip(weapons, shops):
        weapon["upgrades"] = [
            normalize_upgrade(decode_upgrade(raw, weapon), weapon) for raw in raw_tiers
        ]

    ok = check_upgrades(weapons) & check(weapons)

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
