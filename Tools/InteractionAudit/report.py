# ------------------------------------------------------------------------
#  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
#  See LICENSE file in the project root for license information.
# ------------------------------------------------------------------------

"""Summarize one or more AuditInteractionReach JSONL files, one per game."""

import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path


REWARDS = {"Collectable", "Chest", "RareChest"}
# The Unity test also checks the exact missing asset before emitting a skip.
UNAVAILABLE_ROOMS = {"PAL3": {"q01/sa", "q09/cn13a"}, "PAL3A": {"m21/1", "q01/1"}}


def report(path, details):
    with path.open(encoding="utf-8-sig") as source:
        rows = [json.loads(line) for line in source if line.strip()]

    rooms = {row["key"]: row for row in rows if "path" in row}
    unavailable = {row["key"]: row["unavailable"] for row in rows if "unavailable" in row}
    game = rows[0].get("game") if rows else None
    ordinals = defaultdict(list)
    actors = defaultdict(set)
    drained = {(r["key"], r["afterDrain"]): r["drained"] for r in rows if "afterDrain" in r}
    inspected = Counter()
    states = Counter()
    problems = []
    if game not in UNAVAILABLE_ROOMS:
        print("  ERROR Missing or unknown game. Rerun AuditInteractionReach.")
        return True
    if not rooms or rows[0].get("expectedRooms") != len(rooms) or rows[-1].get("completedRooms") != len(rooms):
        problems.append("Incomplete scan or missing coverage markers. Rerun AuditInteractionReach.")
    for field, count in (("expectedRooms", 1), ("completedRooms", 1), ("path", len(rooms)),
                         ("unavailable", len(unavailable)), ("afterDrain", len(drained))):
        if sum(field in row for row in rows) > count:
            problems.append(f"Duplicate {field} records")

    for row in rows:
        if "error" in row:
            problems.append(f"{row.get('key', row.get('script'))} {row['error']}")
        if "result" not in row:
            continue
        room = row["key"]
        if room not in rooms:
            problems.append(f"Missing scene record for {room}")
        if "ordinal" in row:
            ordinals[room].append(row["ordinal"])
        elif "actor" in row:
            actor = row["actor"]
            if actor in actors[room]:
                problems.append(f"{room} duplicate actor #{actor}")
            actors[room].add(actor)
        kind = row["type"]
        result = row["result"]
        target = (room, row.get("id"))
        reward = kind in REWARDS
        if reward:
            inspected[room] += 1
            states[kind] += 1
            if kind == "Collectable" and row["Parameters"][1] == 1:
                states["hidden"] += 1

        if result["state"] in {"no-contact", "no-stance"} and target in drained:
            result = drained[target]
            if reward and result["state"] == "stance":
                states["after drain"] += 1

        state = result["state"]
        states[state] += 1
        label = f"{room} {kind} #{row.get('id', row.get('actor'))}"
        if game == "PAL3A" and kind == "Chest":
            space = result.get("space", {}).get("state")
            if space != "stance":
                problems.append(f"{label} Space {space or 'not checked'}")
            else:
                states["space"] += 1
        if state == "error" or (reward and state not in {"stance", "platform"}):
            problems.append(f"{label} {state} {result.get('reason') or ''}")
        elif reward and state == "stance":
            connected = result["reachesEntrance"]
            if connected is True:
                states["entrance"] += 1
            elif connected is False:
                states["separate"] += 1
                if details or room.startswith("q"):
                    print(f"  Review route to {label}, region size {result['regionSize']}")
            else:
                states["no entrance data"] += 1
        elif reward and state == "platform":
            states["deck rewards"] += 1
        elif details and state in {"no-stance", "invalid-layer", "no-contact"}:
            print(f"  Review {label} {state} {result.get('reason') or ''}")
        elif details and state in {"stance", "contact"} and result["reachesEntrance"] is False:
            print(f"  Review route to {label}, region size {result['regionSize']}")

    for key, message in unavailable.items():
        print(f"  Unavailable {key} {message}")
        if (key not in UNAVAILABLE_ROOMS[game] or key not in rooms or rooms[key]["rewards"]
                or ordinals[key] or actors[key]):
            problems.append(f"Unexpected skipped room {key}")
    for key, room in rooms.items():
        if key not in unavailable:
            if ordinals[key] != list(range(room["objects"])):
                problems.append(f"{key} missing or duplicate scene objects")
            # PAL3A also spawns party stand-ins that are absent from the SCN.
            missing = set(room["npcIds"]) - actors[key]
            if missing:
                problems.append(f"{key} missing NPCs {sorted(missing)}")
        if room["rewards"] != inspected[key]:
            problems.append(f"{key} expected {room['rewards']} rewards, inspected {inspected[key]}")
    for problem in problems:
        print(f"  ERROR {problem}")

    print(f"{len(rooms)} scenes, {len(unavailable)} known unavailable, {len(problems)} errors")
    print(f"{sum(inspected.values())} rewards, {states['Collectable']} pickups "
          f"({states['hidden']} hidden), {states['Chest']} chests, {states['RareChest']} rare chests")
    if game == "PAL3A":
        print(f"{states['space']}/{states['Chest']} ordinary chests with a Space stance")
    print(f"{states['entrance']} connected to an entrance, {states['separate']} separate regions to review, "
          f"{states['no entrance data']} without entrance data, {states['deck rewards']} on platforms")
    print(f"{states['after drain']} rewards checked after drainage (included above)")
    print(f"Other checks: {states['no-stance']} without stance, {states['no-contact']} without trigger contact, "
          f"{states['locked']} locked, {states['inactive']} inactive, {states['duplicate']} duplicate IDs")
    return bool(problems)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reports", nargs="+", type=Path)
    parser.add_argument("--details", action="store_true", help="Include maze regions and trigger candidates")
    args = parser.parse_args()
    failed = False
    for path in args.reports:
        print(path)
        try:
            failed |= report(path, args.details)
        except (OSError, ValueError, KeyError, TypeError) as error:
            print(f"  ERROR Cannot read scan: {error}")
            failed = True
    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
