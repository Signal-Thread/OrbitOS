#!/usr/bin/env python3
"""Updates src/OrbitOS.App/Assets/blueprint-names.txt from the Star Citizen Wiki API. Run it after a game patch."""
import json
import pathlib
import urllib.request

OUT = pathlib.Path(__file__).resolve().parent.parent / "src/OrbitOS.App/Assets/blueprint-names.txt"
URL = "https://api.star-citizen.wiki/api/blueprints?page%5Bsize%5D=200&page%5Bnumber%5D="

names, page, last = set(), 1, 1
while page <= last:
    request = urllib.request.Request(URL + str(page), headers={"User-Agent": "OrbitOS"})
    with urllib.request.urlopen(request, timeout=60) as response:
        answer = json.load(response)
    last = answer["meta"]["last_page"]
    names |= {" ".join((b["output_name"] or "").split()) for b in answer["data"]}
    page += 1

names = sorted((n for n in names if n and "PLACEHOLDER" not in n), key=lambda n: (n.lower(), n))
OUT.write_text("\n".join(names) + "\n", encoding="utf-8", newline="\n")
print(f"{len(names)} names")
