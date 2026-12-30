import json
import os
import unittest

from Options import OptionError
from test.multiworld.test_multiworlds import MultiworldTestBase
from Fill import distribute_items_restrictive
from test.general import setup_multiworld
from worlds.AutoWorld import AutoWorldRegister, call_all

from . import BingoTestBase
from .. import BingoWorld
from ..Generation import create_draw_order
from ..Items import item_name_to_id
from ..Locations import board_lines, location_name_to_id
from ..Rules import balls_needed, goal_balls


class TestDefaults(BingoTestBase):
    def test_slot_data(self) -> None:
        data = json.loads(json.dumps(self.world.fill_slot_data()))
        self.assertEqual(sorted(data["draw_order"]), list(range(1, 100)))
        self.assertEqual(data["goal"], {"type": "lines", "count": 5})

    def test_every_ball_exists(self) -> None:
        draws = sum(i.name == "Bingo Draw" for i in self.multiworld.itempool)
        self.assertEqual(draws + self.world.options.starting_balls.value, 99)

    def test_numbers_open_in_draw_order(self) -> None:
        draws = self.get_items_by_name("Bingo Draw")
        for index, number in enumerate(self.world.draw_order):
            name = f"Number {number}"
            if index >= 5:
                self.assertFalse(self.can_reach_location(name))
                self.collect(draws[index - 5])
            self.assertTrue(self.can_reach_location(name))


class TestCompleteAll(BingoTestBase):
    options = {"max_number": 100, "goal": "complete_all", "line_checks": False, "starting_balls": 1}

    def test_goal_needs_every_ball(self) -> None:
        draws = self.get_items_by_name("Bingo Draw")
        self.assertEqual(len(draws), 99)
        self.collect(draws[:-1])
        self.assertBeatable(False)
        self.collect(draws[-1])
        self.assertBeatable(True)


class TestExtraDraws(BingoTestBase):
    options = {"max_number": 100, "goal": "complete_all", "extra_draws": 10}

    def test_ten_can_be_missed(self) -> None:
        draws = self.get_items_by_name("Bingo Draw")
        self.assertEqual(len(draws) + 5, 110)
        self.collect(draws[:-11])
        self.assertBeatable(False)
        self.collect(draws[-11])
        self.assertBeatable(True)


class TestExtraDrawsWithoutRoom(BingoTestBase):
    options = {"max_number": 100, "line_checks": False, "starting_balls": 5, "extra_draws": 45}

    def test_limited_to_the_fillers(self) -> None:
        self.assertEqual({i.name for i in self.multiworld.itempool}, {"Bingo Draw"})
        self.assertEqual(len(self.multiworld.itempool), 100)


class TestSmallBoard(BingoTestBase):
    options = {"max_number": 55, "goal": "lines", "goal_lines": 16, "starting_balls": 25}


class TestImpossibleGoal(BingoTestBase):
    options = {"max_number": 50, "goal": "lines", "goal_lines": 16}
    auto_construct = False

    def test_rejected(self) -> None:
        with self.assertRaises(OptionError):
            self.world_setup()


class TestManyPlayers(MultiworldTestBase):
    def test_four_independent_slots(self) -> None:
        for seed in range(15):
            with self.subTest(seed=seed):
                self.multiworld = setup_multiworld([BingoWorld] * 4, seed=seed)
                orders = {tuple(w.draw_order) for w in self.multiworld.worlds.values()}
                self.assertEqual(len(orders), 4)
                distribute_items_restrictive(self.multiworld)
                call_all(self.multiworld, "post_fill")
                self.assertTrue(self.multiworld.can_beat_game())
                self.assertFalse(self.multiworld.get_unfilled_locations())


class TestNoCircularWaiting(MultiworldTestBase):
    """Nobody can end up waiting for a player who is waiting for them."""

    def test_playing_with_what_the_client_sees(self) -> None:
        for seed in range(15):
            with self.subTest(seed=seed):
                self.multiworld = setup_multiworld([BingoWorld] * 3, seed=seed)
                distribute_items_restrictive(self.multiworld)
                # Plays with slot_data and received items only, without asking the access rules.
                boards = {p: w.fill_slot_data() for p, w in self.multiworld.worlds.items()}
                balls = {p: board["starting_balls"] for p, board in boards.items()}
                checks = {(loc.player, loc.name): loc.item for loc in self.multiworld.get_locations() if loc.address}
                while True:
                    ready = []
                    for player, board in boards.items():
                        called = set(board["draw_order"][:balls[player]])
                        names = [f"Number {n}" for n in called]
                        names += [name for name, line in board_lines(board["max_number"]).items() if called.issuperset(line)]
                        ready += [(player, name) for name in names if (player, name) in checks]
                    if not ready:
                        break
                    for check in ready:
                        item = checks.pop(check)
                        if item.name == "Bingo Draw":
                            balls[item.player] += 1
                self.assertFalse(checks, "Some checks can never be reached")


class TestSharedVectors(unittest.TestCase):
    """The same file is checked by the C# tests."""

    def test_vectors(self) -> None:
        path = os.environ.get("BINGO_VECTORS")
        if not path:
            self.skipTest("BINGO_VECTORS is not set")
        with open(path, encoding="utf-8") as f:
            vectors = json.load(f)
        self.assertEqual(vectors["items"], item_name_to_id)
        self.assertEqual(vectors["locations"], location_name_to_id)
        for case in vectors["draw_orders"]:
            order = create_draw_order(case["seed_text"], case["max_number"])
            self.assertEqual(order, case["order"])
            self.assertEqual(balls_needed(order)[1], case["line_balls"])
            self.assertEqual({str(n): goal_balls(order, n) for n in range(1, len(board_lines(len(order))) + 1)},
                             case["goal_balls"])
