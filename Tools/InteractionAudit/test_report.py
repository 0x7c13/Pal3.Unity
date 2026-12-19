# ------------------------------------------------------------------------
#  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
#  See LICENSE file in the project root for license information.
# ------------------------------------------------------------------------

from contextlib import redirect_stdout
from io import StringIO
import json
from pathlib import Path
import tempfile
import unittest

from report import report


class ReportTests(unittest.TestCase):
    def setUp(self):
        self.rows = [
            {"game": "PAL3", "expectedRooms": 1},
            {"key": "m09/1", "path": "1.scn", "objects": 2, "rewards": 1, "npcIds": []},
            {"key": "m09/1", "ordinal": 0, "id": 25, "type": "Collectable", "Parameters": [0, 0, 850],
             "result": {"state": "no-stance", "reason": None}},
            {"key": "m09/1", "ordinal": 1, "id": 26, "type": "General", "result": {"state": "indirect"}},
            {"key": "m09/1", "afterDrain": 25, "drained": {"state": "stance", "reachesEntrance": True}},
            {"completedRooms": 1},
        ]

    def check(self, rows, failed):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "scan.jsonl"
            path.write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")
            output = StringIO()
            with redirect_stdout(output):
                self.assertEqual(report(path, details=True), failed, output.getvalue())

    def test_drained_floor_is_valid_but_missing_stance_is_not(self):
        self.check(self.rows, False)
        del self.rows[4]
        self.check(self.rows, True)

    def test_missing_room_or_partial_report_fails(self):
        self.check([], True)
        self.check(self.rows[:-1], True)
        self.rows[0]["expectedRooms"] = 2
        self.check(self.rows, True)

    def test_missing_or_duplicate_non_reward_fails(self):
        self.check(self.rows[:3] + self.rows[4:], True)
        self.rows[3]["ordinal"] = 0
        self.check(self.rows, True)

    def test_duplicate_markers_scene_and_drained_records_fail(self):
        for index in (0, 1, 4, 5):
            with self.subTest(index=index):
                self.check(self.rows[:index + 1] + self.rows[index:], True)

    def test_authored_npc_cannot_be_replaced_by_a_party_member(self):
        self.rows[1]["npcIds"] = [11]
        actor = {"key": "m09/1", "type": "StoryNpc", "actor": 252, "result": {"state": "indirect"}}
        self.rows.insert(-1, actor)
        self.check(self.rows, True)
        self.rows.insert(-1, dict(actor, actor=11))
        self.check(self.rows, False)
        self.rows.insert(-1, actor)
        self.check(self.rows, True)

    def test_pal3a_chest_requires_both_inputs(self):
        self.rows[0]["game"] = "PAL3A"
        self.rows[2]["type"] = "Chest"
        result = {"state": "stance", "reachesEntrance": True}
        self.rows[2]["result"] = result
        self.check(self.rows, True)
        result["space"] = {"state": "no-stance"}
        self.check(self.rows, True)
        result["space"]["state"] = "stance"
        self.check(self.rows, False)

    def test_scene_and_script_exceptions_fail(self):
        for error in ({"key": "m09/1", "error": "load failed"}, {"script": "q01.sce", "error": "parse failed"}):
            self.check(self.rows[:-1] + [error, self.rows[-1]], True)

    def test_unavailable_scene_must_be_empty_of_rewards(self):
        rows = [self.rows[0], dict(self.rows[1], key="q01/sa"),
                {"key": "q01/sa", "unavailable": "missing asset"}, self.rows[-1]]
        self.check(rows, True)
        rows[1]["rewards"] = 0
        self.check(rows, False)
        self.check(rows[:3] + rows[2:], True)
        rows[0]["game"] = "PAL3A"
        self.check(rows, True)
        rows[1]["key"] = rows[2]["key"] = "m09/1"
        self.check(rows, True)


if __name__ == "__main__":
    unittest.main()
