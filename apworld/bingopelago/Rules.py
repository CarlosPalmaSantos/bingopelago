"""Every rule has the same shape: "at least N balls". Number k of the draw order needs k balls."""
from typing import TYPE_CHECKING, Callable

from BaseClasses import CollectionState

from .Items import BINGO_DRAW
from .Locations import board_lines, number_name
from .Regions import VICTORY

if TYPE_CHECKING:
    from . import BingoWorld


def balls_needed(draw_order: list[int]) -> tuple[dict[str, int], dict[str, int]]:
    """Balls needed for each number location and for each line."""
    position = {number: index for index, number in enumerate(draw_order, 1)}
    numbers = {number_name(n): p for n, p in position.items()}
    lines = {name: max(position[n] for n in line) for name, line in board_lines(len(draw_order)).items()}
    return numbers, lines


def goal_balls(draw_order: list[int], goal_lines: int | None) -> int:
    """Balls needed for the goal. None means the whole board."""
    if goal_lines is None:
        return len(draw_order)
    return sorted(balls_needed(draw_order)[1].values())[goal_lines - 1]


def set_rules(world: "BingoWorld") -> None:
    player = world.player
    starting = world.options.starting_balls.value

    def has_balls(balls: int) -> Callable[[CollectionState], bool]:
        draws = max(0, balls - starting)
        return lambda state: state.has(BINGO_DRAW, player, draws)

    numbers, lines = balls_needed(world.draw_order)
    for name, balls in numbers.items():
        world.get_location(name).access_rule = has_balls(balls)
    if world.options.line_checks:
        for name, balls in lines.items():
            world.get_location(name).access_rule = has_balls(balls)

    world.get_location(VICTORY).access_rule = has_balls(goal_balls(world.draw_order, world.goal_lines))
    world.multiworld.completion_condition[player] = lambda state: state.has(VICTORY, player)
