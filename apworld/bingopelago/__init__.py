import logging
from typing import Any, ClassVar

from BaseClasses import Tutorial
from Options import OptionError
from worlds.AutoWorld import WebWorld, World

from .Generation import create_draw_order
from .Items import BINGO_DRAW, CONFETTI, GAME_NAME, BingoItem, item_classifications, item_name_to_id
from .Locations import (board_lines, column_locations, location_name_to_id, number_locations, row_locations)
from .Options import BingoOptions, Goal, option_groups
from .Regions import create_regions
from .Rules import set_rules

SLOT_DATA_SCHEMA = 1


class BingoWebWorld(WebWorld):
    game = GAME_NAME
    theme = "partyTime"
    tutorials = [Tutorial(
        "Multiworld Setup Guide",
        "A guide to playing Bingopelago in an Archipelago multiworld.",
        "English",
        "setup_en.md",
        "setup/en",
        ["Bingopelago"],
    )]
    option_groups = option_groups


class BingoWorld(World):
    """A full bingo board where every number is a check and every ball you call comes from the multiworld."""

    game = GAME_NAME
    web = BingoWebWorld()
    options_dataclass = BingoOptions
    options: BingoOptions

    item_name_to_id: ClassVar[dict[str, int]] = item_name_to_id
    location_name_to_id: ClassVar[dict[str, int]] = location_name_to_id
    location_name_groups: ClassVar[dict[str, set[str]]] = {
        "Numbers": set(number_locations),
        "Rows": set(row_locations),
        "Columns": set(column_locations),
        "Lines": set(row_locations) | set(column_locations),
    }

    draw_order: list[int]
    goal_lines: int | None
    """Lines needed to win, or None when the goal is the whole board."""

    def generate_early(self) -> None:
        max_number = self.options.max_number.value
        self.goal_lines = None
        if self.options.goal == Goal.option_lines:
            self.goal_lines = self.options.goal_lines.value
            available = len(board_lines(max_number))
            if self.goal_lines > available:
                raise OptionError(
                    f"{self.player_name}: goal_lines is {self.goal_lines}, but a board of {max_number} numbers "
                    f"only has {available} lines.")
        # The random part keeps the order from being guessable from the public seed name.
        self.draw_order = create_draw_order(
            f"{self.multiworld.seed_name}:{self.player}:{self.random.getrandbits(64)}", max_number)

    def create_regions(self) -> None:
        create_regions(self)

    def create_items(self) -> None:
        # Starting balls plus one draw per remaining number call the whole board. Extra draws replace fillers.
        draws = self.options.max_number.value - self.options.starting_balls.value
        fillers = len(self.multiworld.get_unfilled_locations(self.player)) - draws
        extra = min(self.options.extra_draws.value, fillers)
        if extra < self.options.extra_draws.value:
            logging.warning(f"{self.player_name}: there is only room for {extra} of the "
                            f"{self.options.extra_draws.value} extra draws.")
        draws += extra
        fillers -= extra
        self.multiworld.itempool += [self.create_item(BINGO_DRAW) for _ in range(draws)]
        self.multiworld.itempool += [self.create_item(CONFETTI) for _ in range(fillers)]

    def set_rules(self) -> None:
        set_rules(self)

    def create_item(self, name: str) -> BingoItem:
        return BingoItem(name, item_classifications[name], item_name_to_id[name], self.player)

    def get_filler_item_name(self) -> str:
        return CONFETTI

    def fill_slot_data(self) -> dict[str, Any]:
        goal = {"type": "complete_all", "count": 0} if self.goal_lines is None \
            else {"type": "lines", "count": self.goal_lines}
        return {
            "schema": SLOT_DATA_SCHEMA,
            "seed": self.multiworld.seed_name,
            "max_number": self.options.max_number.value,
            "goal": goal,
            "line_checks": bool(self.options.line_checks),
            "starting_balls": self.options.starting_balls.value,
            "draw_order": self.draw_order,
        }
