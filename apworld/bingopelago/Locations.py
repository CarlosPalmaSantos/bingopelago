"""Static location table. IDs are part of the contract with the client (Bingopelago.Core/Ids.cs)."""
from BaseClasses import Location

from .Items import GAME_NAME

MIN_NUMBER = 50
MAX_NUMBER = 100
BOARD_WIDTH = 10
MAX_ROWS = MAX_NUMBER // BOARD_WIDTH

NUMBER_BASE = 1000
ROW_BASE = 1200
COLUMN_BASE = 1220


class BingoLocation(Location):
    game = GAME_NAME


def number_name(number: int) -> str:
    return f"Number {number}"


def row_name(row: int) -> str:
    return f"Row {row} Complete"


def column_name(column: int) -> str:
    return f"Column {column} Complete"


number_locations = {number_name(n): NUMBER_BASE + n for n in range(1, MAX_NUMBER + 1)}
row_locations = {row_name(r): ROW_BASE + r for r in range(1, MAX_ROWS + 1)}
column_locations = {column_name(c): COLUMN_BASE + c for c in range(1, BOARD_WIDTH + 1)}

location_name_to_id: dict[str, int] = {**number_locations, **row_locations, **column_locations}


def board_lines(max_number: int) -> dict[str, list[int]]:
    """Every row and column of the board, with the numbers that are actually in it."""
    rows = -(-max_number // BOARD_WIDTH)
    lines = {
        row_name(r): [n for n in range((r - 1) * BOARD_WIDTH + 1, r * BOARD_WIDTH + 1) if n <= max_number]
        for r in range(1, rows + 1)
    }
    for c in range(1, BOARD_WIDTH + 1):
        lines[column_name(c)] = list(range(c, max_number + 1, BOARD_WIDTH))
    return lines
