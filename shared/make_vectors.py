#!/usr/bin/env python3
"""Rewrites test_vectors.json from the APWorld. Run it from an Archipelago source checkout that contains the world:
python make_vectors.py. Only needed if the contract changes on purpose."""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path.cwd()))
from worlds.bingopelago.Generation import create_draw_order  # noqa: E402
from worlds.bingopelago.Items import item_name_to_id  # noqa: E402
from worlds.bingopelago.Locations import board_lines, location_name_to_id  # noqa: E402
from worlds.bingopelago.Rules import balls_needed, goal_balls  # noqa: E402

cases = []
for seed_text, max_number in (("alpha:1:0", 99), ("alpha:2:0", 100), ("ñandú:3:18446744073709551615", 55)):
    order = create_draw_order(seed_text, max_number)
    cases.append({"seed_text": seed_text, "max_number": max_number, "order": order,
                  "line_balls": balls_needed(order)[1],
                  "goal_balls": {str(n): goal_balls(order, n) for n in range(1, len(board_lines(max_number)) + 1)}})
target = Path(__file__).resolve().parent / "test_vectors.json"
target.write_text(json.dumps({"items": item_name_to_id, "locations": location_name_to_id, "draw_orders": cases},
                             ensure_ascii=False), encoding="utf-8")
print(f"Wrote {target}")
