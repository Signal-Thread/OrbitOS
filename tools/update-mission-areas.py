#!/usr/bin/env python3
"""Updates src/OrbitOS.App/Assets/mission-areas.json from the Star Citizen Wiki API. Run it after a game patch.

Where a mission is offered is only in the answer for that one mission, so this asks for every mission that rewards a
blueprint (over 800 requests, four at a time), and the app ships the result.

systems   the planets of each star system, counted from the star
areas     by star system: "near" has the places worth naming, "also" the smaller ones that belong to the same area
missions  the mission's id, and which area it is offered in (missions the Wiki has no place for are left out)
"""
import concurrent.futures
import json
import pathlib
import re
import urllib.request

OUT = pathlib.Path(__file__).resolve().parent.parent / "src/OrbitOS.App/Assets/mission-areas.json"
API = "https://api.star-citizen.wiki/api/"
LANDMARKS = {"Manmade", "Manmade_VisibleOnInteraction", "Outpost"}
# Clinics repeat the station they are in; the others are not names a player sees.
UNNAMED = re.compile(r"clinic|c l i n i c|^r r |farstat|uninitialized", re.IGNORECASE)


def get(path):
    request = urllib.request.Request(API + path, headers={"User-Agent": "OrbitOS"})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                return json.load(response)
        except OSError:
            if attempt == 2:
                raise


def system_of(place):
    name = place["name"] if place["type"] in ("SolarSystem", "Star") else place["system"]
    return (name or "").removesuffix(" System")


ids, page, last = [], 1, 1
while page <= last:
    answer = get(f"missions?filter%5Bhas_blueprints%5D=1&page%5Bsize%5D=200&page%5Bnumber%5D={page}")
    last = answer["meta"]["last_page"]
    ids += [m["uuid"] for m in answer["data"]]
    page += 1

with concurrent.futures.ThreadPoolExecutor(4) as pool:
    details = list(pool.map(lambda i: get("missions/" + i)["data"], ids))
    places = {d["uuid"]: [p for group in d["starmap_locations"] or [] if group["purpose"] == "availability"
                          for p in group["locations"] if p["name"]] for d in details}
    planets = {p["uuid"]: p for found in places.values() for p in found if p["type"] == "Planet"}
    tags = dict(zip(planets, pool.map(lambda i: get("locations/" + i)["data"]["tag"]["name"], planets)))

systems = {}
for uuid in sorted(planets, key=lambda i: tags[i]):   # "Pyro1", "Pyro2", ...
    systems.setdefault(system_of(planets[uuid]), []).append(planets[uuid]["name"])


def area_of(found):
    area = {}
    for system in sorted({system_of(p) for p in found} - {""}):
        here = [p for p in found if system_of(p) == system]
        names = {p["name"] for p in here if p["type"] == "Planet"}
        if any(p["type"] in ("SolarSystem", "Star") for p in here) or names == set(systems.get(system, [])):
            area[system] = {"near": systems.get(system, [])}   # all of it
            continue
        near = [n for n in systems.get(system, []) if n in names]
        near += sorted({p["name"] for p in here if p["type"] in LANDMARKS and not UNNAMED.search(p["name"])})
        rest = sorted({p["name"] for p in here if "UNINITIALIZED" not in p["name"]} - set(near))
        area[system] = {"near": near or rest, "also": rest if near else []}
    return area


areas, missions = [], {}
for uuid in sorted(places):
    if area := area_of(places[uuid]):
        if area not in areas:
            areas.append(area)
        missions[uuid] = areas.index(area)

lines = ['{"systems": ' + json.dumps(systems, ensure_ascii=False) + ",", '"areas": [']
lines.append(",\n".join(json.dumps(a, ensure_ascii=False) for a in areas))
lines += ["],", '"missions": {', ",\n".join(f'"{m}": {a}' for m, a in missions.items()), "}}"]
OUT.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
print(f"{len(ids)} missions, {len(missions)} with a place, {len(areas)} areas, systems: {systems}")
