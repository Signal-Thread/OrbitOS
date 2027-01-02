#!/usr/bin/env python3
"""Updates src/OrbitOS.App/Assets/reputation-ladders.json from the Star Citizen Wiki API. Run it after a game patch.

factions  the names of everyone the player can have a reputation with
ladders   the ranks of each ladder the Wiki has, lowest first, with the points each starts at. Several factions share
          one, and the Wiki gives only one per faction, so some that the game shows are not here.
"""
import concurrent.futures
import json
import pathlib
import urllib.request

OUT = pathlib.Path(__file__).resolve().parent.parent / "src/OrbitOS.App/Assets/reputation-ladders.json"
API = "https://api.star-citizen.wiki/api/factions"


def get(path):
    request = urllib.request.Request(API + path, headers={"User-Agent": "OrbitOS"})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                return json.load(response)
        except OSError:
            if attempt == 2:
                raise


found, page, last = [], 1, 1
while page <= last:
    answer = get(f"?page%5Bsize%5D=200&page%5Bnumber%5D={page}")
    last = answer["meta"]["last_page"]
    found += [f["uuid"] for f in answer["data"] if f["has_reputation"]]
    page += 1
with concurrent.futures.ThreadPoolExecutor(4) as pool:
    factions = list(pool.map(lambda i: get("/" + i)["data"], found))

ladders = {}
for faction in factions:
    ladder = faction["reputation_ladder"]
    if not ladder:
        continue
    ranks = sorted(ladder["standings"], key=lambda s: s["min_reputation"])
    if any(not r["display_name"] or "PLACEHOLDER" in r["display_name"] for r in ranks):
        continue
    # Below zero the page shows only Not Eligible.
    ladders[ladder["scope_name"]] = [[r["display_name"], r["min_reputation"]] for r in ranks
                                     if r["min_reputation"] >= 0 or r["display_name"] == "Not Eligible"]

names = sorted({f["name"] for f in factions if f["name"] and "PLACEHOLDER" not in f["name"]}, key=lambda n: (n.lower(), n))
lines = ['{"factions": ' + json.dumps(names, ensure_ascii=False) + ",", '"ladders": {']
lines.append(",\n".join(f"{json.dumps(k)}: {json.dumps(ladders[k], ensure_ascii=False)}" for k in sorted(ladders)))
lines.append("}}")
OUT.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
print(f"{len(names)} factions, {len(ladders)} ladders")
