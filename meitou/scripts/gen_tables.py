"""The C# tables of the port, generated from the original's C++ sources at the parity commit.

    python scripts/gen_tables.py            write src/Nitoryu.Core/Generated
    python scripts/gen_tables.py --check    exit 1 if a table differs from its source

The sources are read with git from the original repository, never from its working tree. Only the listed macro
rows and predicates are translated; anything the parser does not recognise is an error, not a skipped row.
"""
import hashlib
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ORIGINAL = ROOT.parent
COMMIT = "v1.4.0"
OUT = ROOT / "src/Nitoryu.Core/Generated"
PAGE = ROOT / "src/Nitoryu.Meitou/Generated/SettingsPage.g.cs"
# Rows of the original's menu that would do nothing here: the client's character panel always counts what the fight counts.
LEFT_OUT = {("Stats", "panel_pair_bonus")}
LATE = {("Stats", "show"), ("Stats", "group")}   # the client asks for the skill once, when it starts
TYPES = {"F": "Float", "I": "Int", "B": "Bool", "C": "Curve", "L": "List", "S": "Text"}
KINDS = {"T": "Toggle", "I": "Whole", "N": "Number", "C": "Choice", "S": "Text", "L": "ListItem"}
ANY = "1.0e9"


def source(name):
    data = subprocess.run(["git", "-C", ORIGINAL, "show", f"{COMMIT}:src/{name}"], check=True, capture_output=True).stdout
    return data.decode("utf-8").replace("\r\n", "\n"), hashlib.sha256(data).hexdigest()


def macro(text, name):
    """The body of a macro, its continuation lines joined."""
    lines = text[re.search(rf"^#define {name}\(", text, re.M).end():].split("\n")
    end = next(i for i, line in enumerate(lines) if not line.rstrip().endswith("\\"))
    return " ".join(line.rstrip().removesuffix("\\") for line in lines[:end + 1]).split(")", 1)[1]


def rows(body, names):
    """Every NAME(arguments) of a macro body, with the arguments as text; strings stay quoted. Nothing may be left over."""
    found, at = [], 0
    token = re.compile(r'"(?:[^"\\]|\\.)*"|[^,()"]+|[,()]')
    while body[at:].strip():
        head = re.compile(rf"\s*({'|'.join(names)})\(").match(body, at)
        if not head:
            raise SystemExit(f"cannot read: {body[at:at + 80]!r}")
        at, arguments, current = head.end(), [], ""
        while True:
            part = token.match(body, at)
            if not part:
                raise SystemExit(f"cannot read: {body[at:at + 80]!r}")
            at = part.end()
            if part[0] in ",)":
                arguments.append(current.strip())
                current = ""
                if part[0] == ")":
                    break
            elif part[0] == "(":
                raise SystemExit(f"nested call in {arguments}")
            else:
                current += part[0]
        found.append((head[1], arguments))
    return found


def name(text):
    """CLIP_X_CUT -> XCut."""
    return "".join(word.capitalize() for word in text.split("_"))


def number(text):
    text = text.replace("NITORYU_ANY", ANY)
    float(text)
    return text


def boolean(text):
    return {"1": "true", "0": "false", "true": "true", "false": "false"}[text]


def clips_in(text, function):
    """The clips a predicate of Moves.h names."""
    body = re.search(rf"inline bool {function}\(int clip\)([^}}]*)}}", text)[1]
    return [name(c[5:]) for c in re.findall(r"arms::(CLIP_\w+)", body)]


def settings():
    text, one = source("SettingsDef.h")
    limits, two = source("SettingsBounds.h")
    bounds = {a[0]: a[1:] for _, a in rows(macro(limits, "NITORYU_SETTING_BOUNDS"), "X")}
    table = [a for _, a in rows(macro(text, "NITORYU_SETTINGS"), "X")]
    ids = {a[0] for a in table}
    if len(ids) != len(table) or not {a[0] for a in table if a[1] in "FICL"} <= set(bounds) <= ids:
        raise SystemExit("the settings and their ranges do not match")
    lines = [f"    {name(a[0])}," for a in table]
    data = [f"        new(SettingId.{name(a[0])}, SettingType.{TYPES[a[1]]}, {', '.join(a[2:7])}, "
            f"{', '.join(map(number, bounds.get(a[0], ['0', '0'])))},\n            {a[7]})," for a in table]
    return {"SettingsDef.h": one, "SettingsBounds.h": two}, f"""public enum SettingId
{{
{chr(10).join(lines)}
}}

public static partial class SettingTable
{{
    public static readonly IReadOnlyList<Setting> All =
    [
{chr(10).join(data)}
    ];
}}
"""


def menu():
    text, digest = source("McmDef.h")
    pages = [a for _, a in rows(macro(text, "NITORYU_MCM_PAGES"), "P")]
    lines, heading = [], ("0", '""')
    for kind, a in rows(macro(text, "NITORYU_MCM_ROWS"), "HX"):
        if kind == "H":
            heading = a[0], a[1]
            lines.append(f"        new({a[0]}, {a[1]}, {a[2]}),")
        elif a[0] != heading[0]:
            raise SystemExit(f"{a[1]}.{a[2]} is not on the page of its heading")
        else:
            lines.append(f"        new({a[0]}, {heading[1]}, {a[1]}, {a[2]}, MenuKind.{KINDS[a[3]]}, {a[4]}, {number(a[5])}, {number(a[6])}, "
                         f"{int(a[7])}, {boolean(a[8])}, {a[9]},\n            {a[10]}, {a[11]}),")
    return {"McmDef.h": digest}, f"""public static class MenuTable
{{
    public static readonly IReadOnlyList<MenuPage> Pages =
    [
{chr(10).join(f"        new({', '.join(a)})," for a in pages)}
    ];

    public static readonly IReadOnlyList<MenuEntry> Entries =
    [
{chr(10).join(lines)}
    ];
}}
"""


def page():
    """The menu as the client wants it: one public property per row."""
    text, digest = source("McmDef.h")
    lines, heading, n = [], "", 0
    for kind, a in rows(macro(text, "NITORYU_MCM_ROWS"), "HX"):
        if kind == "H":
            heading = a[2]
        else:
            section, key = a[1].strip('"'), a[2].strip('"')
            if (section, key) not in LEFT_OUT:
                more = f", SubGroup = {heading}"
                kinds, value = {"T": "bool", "L": "bool", "I": "int", "N": "float", "C": "string"}[a[3]], f"[{n}]"
                if a[3] in "IN":
                    more += f", Min = {number(a[5])}, Max = {number(a[6])}, Step = {'1' if a[3] == 'I' else '0.' + '0' * (int(a[7]) - 1) + '1'}"
                if a[3] == "C":
                    more += ", Options = [" + ", ".join('"' + c.split("=", 1)[1] + '"' for c in a[9].strip('"').split("|")) + "]"
                name_ = f"{section}_{key}" + (f"_{int(float(a[5]))}" if a[3] == "L" else "")
                late = " + Restart" if (section, key) in LATE else ""
                lines.append(f"    [Setting({a[10]}{more},\n        Hint = {a[11]}{late})]\n    public {kinds} {name_} {{ get => Get<{kinds}>({n}); set => Set({n}, value); }}")
        n += 1
    return {"McmDef.h": digest}, f"""internal sealed partial class SettingsPage
{{
{chr(10).join(lines)}
}}
"""


def ini_keys():
    text, digest = source("IniKeysGen.h")
    macros = re.findall(r"^#define (\w+)\(X\)", text, re.M)
    if len(macros) != 2:
        raise SystemExit(f"IniKeysGen.h: {macros}")
    keys, retired = (rows(macro(text, m), "X") for m in macros)
    return {"IniKeysGen.h": digest}, f"""public static class IniKeys
{{
    public static readonly IReadOnlySet<string> Known = new HashSet<string>
    {{
{chr(10).join(f"        {a[0]}," for _, a in keys)}
    }};

    /// <summary>An old key and the one that replaced it.</summary>
    public static readonly IReadOnlyDictionary<string, string> Retired = new Dictionary<string, string>
    {{
{chr(10).join(f"        [{a[0]}] = {a[1]}," for _, a in retired)}
    }};
}}
"""


def clips():
    text, one = source("ClipsGen.h")
    moves, two = source("Moves.h")
    table = [a for _, a in rows(macro(text, "NITORYU_L3_CLIPS"), "X")]
    holds = {a[0]: a[1:] for _, a in rows(macro(text, "NITORYU_L3_HOLDS"), "X")}
    own = [name(a[0][5:]) for _, a in rows(macro(text, "NITORYU_L3_TRAVEL"), "X")]
    twin, tail, shift = (clips_in(moves, f) for f in ("twinClip", "longTail", "spotShift"))
    side = clips_in(moves, "sideTravel") + shift
    known = [name(a[0][5:]) for a in table]
    if not {*own, *twin, *shift, *side} <= set(known) or not set(shift + tail) <= set(own):
        raise SystemExit("Moves.h and ClipsGen.h name different clips")
    lines = []
    for a, clip in zip(table, known):
        extra = [f"{key} = true" for key, group in (("TwinArms", twin), ("LongTail", tail), ("OwnTravel", own), ("SideTravel", side)) if clip in group]
        if a[0] in holds:
            extra.append(f"Hold = ({', '.join(holds[a[0]])})")
        lines.append(f"        new(ClipId.{clip}, {a[1]}, {a[2]}, {a[3]}, {a[6]}, {a[7].replace('NULL', 'null')})"
                     + (f" {{ {', '.join(extra)} }}" if extra else "") + ",")
    seconds = {k: re.search(rf"SheatheDef {k} = {{(.*?)}};", moves)[1].strip() for k in ("back", "onHip", "chiburi", "chiburiHip")}
    grip = re.search(r"drawGripS\(\) {{ return (.*?);".replace("{{", "{"), moves)[1]
    records = re.findall(r'\{\s*(\d+),\s*("nitoryu-[\w-]+"),\s*("\w*"),\s*(NULL|"[^"]+"),\s*\{\s*(\w+),', moves[moves.index("RECORDS[] = {"):])
    if len(records) != 11:
        raise SystemExit(f"Moves.h: {len(records)} records")
    sheathes = [("Sheathe", "back"), ("SheatheHip", "onHip"), ("Chiburi", "chiburi"), ("ChiburiHip", "chiburiHip")]
    return {"ClipsGen.h": one, "Moves.h": two}, f"""public enum ClipId
{{
{chr(10).join(f"    {c}," for c in known)}
}}

public static class ClipTable
{{
    /// <summary>In <see cref="ClipId"/> order.</summary>
    public static readonly IReadOnlyList<Clip> All =
    [
{chr(10).join(lines)}
    ];

    /// <summary>When the blades are home in their sheaths and how long the clip is, seconds from its start.</summary>
    public static readonly IReadOnlyDictionary<ClipId, SheatheTimes> Sheathes = new Dictionary<ClipId, SheatheTimes>
    {{
{chr(10).join(f"        [ClipId.{c}] = new({seconds[k]})," for c, k in sheathes)}
    }};

    /// <summary>When the dual draw has both blades in the hands, seconds from its start.</summary>
    public const float DrawGrip = {grip};

    /// <summary>The technique records of <c>Nitoryu.mod</c>. A strike with a source takes that vanilla record's timing.</summary>
    public static readonly IReadOnlyList<MoveRecord> Records =
    [
{chr(10).join(f"        new({n}, {key}, {tag}, {src.replace('NULL', 'null')}, MoveKind.{kind.capitalize()})," for n, key, tag, src, kind in records)}
    ];
}}
"""


def files():
    made = {}
    for file, build in (("Settings", settings), ("Menu", menu), ("IniKeys", ini_keys), ("Clips", clips), ("SettingsPage", page)):
        sources, body = build()
        header = "".join(f"//   {k} sha256 {v}\n" for k, v in sources.items())
        path, space = (PAGE, "using Meitou.Modding;\n\nnamespace Nitoryu.Port") if build is page else (OUT / f"{file}.g.cs", "namespace Nitoryu.Core")
        made[path] = (f"// <auto-generated>\n// By scripts/gen_tables.py from the original Nitoryu 1.4.0, commit {COMMIT}:\n{header}"
                                      f"// </auto-generated>\n{space};\n\n{body}")
    return made


if __name__ == "__main__":
    made, stale = files(), []
    for path, text in made.items():
        if not path.exists() or path.read_text(encoding="utf-8") != text:
            stale.append(path.name)
            if "--check" not in sys.argv:
                path.parent.mkdir(exist_ok=True)
                path.write_text(text, encoding="utf-8", newline="\n")
    stale += [p.name for p in OUT.glob("*.g.cs") if p not in made]
    print("changed" if stale else "up to date", *stale)
    if stale and "--check" in sys.argv:
        raise SystemExit(1)
