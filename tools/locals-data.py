#!/usr/bin/env python3
"""Builds Stingray Server's local-station data (Live/Data/locals.json.gz) from public-domain US sources:

- FCC LMS public database (facility.dat): licensed full-power, Class A and low-power digital TV stations, with call
  sign, community of license, network and virtual channel where given, and market name.
  https://enterpriseefiling.fcc.gov/dataentry/api/download/dbfile/Current_LMS_Dump.zip
- US Census gazetteers (2024): ZIP code tabulation area centres, and place centres (to place each community).
  https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2024_Gazetteer/

Usage: tools/locals-data.py <folder with facility.dat, 2024_Gaz_zcta_national.txt, 2024_Gaz_place_national.txt>
"""
import csv, gzip, json, os, re, sys

csv.field_size_limit(10**9)
folder = sys.argv[1]
SUFFIX = re.compile(r"-(TV|DT|CD|LD|LP|CA)\d?$")
SERVICES = {"DTV": "full", "DCA": "classa", "LPD": "low"}


def norm_place(name):
    name = re.sub(r"\s+(city|town|village|CDP|borough|municipality|city and borough|urban county|consolidated government.*|metropolitan government.*|unified government.*)$", "", name.strip(), flags=re.I)
    return re.sub(r"[^a-z0-9]", "", name.lower().replace("saint ", "st ").replace("st. ", "st "))


places = {}
with open(os.path.join(folder, "2024_Gaz_place_national.txt"), encoding="latin-1") as f:
    for row in csv.DictReader(f, delimiter="\t"):
        row = {k.strip(): (v or "").strip() for k, v in row.items()}
        key = (row["USPS"], norm_place(row["NAME"]))
        places.setdefault(key, (round(float(row["INTPTLAT"]), 3), round(float(row["INTPTLONG"]), 3)))

zips = {}
with open(os.path.join(folder, "2024_Gaz_zcta_national.txt"), encoding="latin-1") as f:
    for row in csv.DictReader(f, delimiter="\t"):
        row = {k.strip(): (v or "").strip() for k, v in row.items()}
        zips[row["GEOID"]] = [round(float(row["INTPTLAT"]), 3), round(float(row["INTPTLONG"]), 3)]

stations, unplaced = {}, 0
with open(os.path.join(folder, "facility.dat"), encoding="latin-1") as f:
    for row in csv.DictReader(f, delimiter="|"):
        if row["active_ind"] != "Y" or row["facility_status"] not in ("LICEN", "LICRP", "LICSL") or row["service_code"] not in SERVICES:
            continue
        call = SUFFIX.sub("", row["callsign"].strip().upper())
        if not re.fullmatch(r"[KW][A-Z]{2,3}", call):
            continue
        key = (row["community_served_state"].strip(), norm_place(row["community_served_city"]))
        where = places.get(key)
        if where is None:
            unplaced += 1
            continue
        service = SERVICES[row["service_code"]]
        prev = stations.get(call)
        # one entry per call sign: the full-power one wins
        if prev is not None and ["full", "classa", "low"].index(prev[7]) <= ["full", "classa", "low"].index(service):
            continue
        stations[call] = [call, row["community_served_city"].strip().title(), row["community_served_state"].strip(),
                          where[0], where[1], (row["network_affiliation"] or "").strip().upper()[:12],
                          (row["tv_virtual_channel"] or "").strip(), service, (row["nielsen_dma_rank"] or "").strip().title()]

out = os.path.join(os.path.dirname(__file__), "..", "server", "src", "Jellyfin.Plugin.ImmichSync", "Live", "Data", "locals.json.gz")
with gzip.open(out, "wt", encoding="utf-8") as f:
    json.dump({"source": "FCC LMS public database and US Census 2024 gazetteers (public domain)",
               "stations": sorted(stations.values()), "zips": zips}, f, separators=(",", ":"))
print(f"{len(stations)} stations ({unplaced} not placed), {len(zips)} ZIP areas -> {os.path.getsize(out)} bytes")
