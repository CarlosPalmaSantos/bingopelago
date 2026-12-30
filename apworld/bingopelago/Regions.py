from typing import TYPE_CHECKING

from BaseClasses import ItemClassification, Region

from .Items import BingoItem
from .Locations import BingoLocation, board_lines, location_name_to_id, number_name

if TYPE_CHECKING:
    from . import BingoWorld

VICTORY = "Bingo!"


def create_regions(world: "BingoWorld") -> None:
    menu = Region("Menu", world.player, world.multiworld)
    board = Region("Board", world.player, world.multiworld)
    world.multiworld.regions += [menu, board]
    menu.connect(board, "Open the board")

    max_number = world.options.max_number.value
    names = [number_name(n) for n in range(1, max_number + 1)]
    if world.options.line_checks:
        names += board_lines(max_number)
    board.add_locations({name: location_name_to_id[name] for name in names}, BingoLocation)

    victory = BingoLocation(world.player, VICTORY, None, board)
    victory.place_locked_item(BingoItem(VICTORY, ItemClassification.progression, None, world.player))
    board.locations.append(victory)
