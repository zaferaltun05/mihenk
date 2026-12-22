"""Builds src/Modules/LanRadar.Core/Data/oui.txt.gz from the public IEEE list (https://standards-oui.ieee.org/oui/oui.csv)."""
import csv, gzip, re, sys

SUFFIX = re.compile(r"[\s,.]+(co|ltd|inc|corp|corporation|corporate|incorporated|gmbh|llc|limited|company|s\.?a|ag|b\.?v|kg|plc|srl|oy|ab|international|technologies|technology|electronics)\.?$", re.I)

def short(name):
    name = " ".join(name.split())
    while True:
        cut = SUFFIX.sub("", name).rstrip(" ,.&(")
        if cut == name or len(cut) < 2:
            return name[:40]
        name = cut

with open(sys.argv[1], encoding="utf-8", newline="") as f:
    rows = sorted({r["Assignment"]: short(r["Organization Name"]) for r in csv.DictReader(f)}.items())
text = "".join(f"{p}\t{n}\n" for p, n in rows)
with open(sys.argv[2], "wb") as out, gzip.GzipFile("", "wb", 9, out, mtime=0) as z:
    z.write(text.encode())
print(len(rows), "prefixes")
