from dataclasses import dataclass

from Options import Choice, DefaultOnToggle, NamedRange, OptionGroup, PerGameCommonOptions, Range, StartInventoryPool

from .Locations import MAX_NUMBER, MIN_NUMBER


class MaxNumber(NamedRange):
    """Highest number on the board. The board holds every number from 1 to this one, and each number is a check."""
    display_name = "Max Number"
    range_start = MIN_NUMBER
    range_end = MAX_NUMBER
    default = 99
    special_range_names = {"classic": 99, "full_hundred": 100}


class Goal(Choice):
    """What you need to do to finish.

    Lines: complete the number of rows and/or columns set in Goal Lines.
    Complete All: mark every number on the board."""
    display_name = "Goal"
    option_lines = 0
    option_complete_all = 1
    default = 0


class GoalLines(Range):
    """How many rows and/or columns you need when the goal is Lines.
    A board of 91 or more numbers has 20 lines. Smaller boards have fewer rows."""
    display_name = "Goal Lines"
    range_start = 1
    range_end = 20
    default = 5


class LineChecks(DefaultOnToggle):
    """Completing a row or a column is also a check."""
    display_name = "Line Checks"


class StartingBalls(Range):
    """How many balls you can call before receiving any Bingo Draw."""
    display_name = "Starting Balls"
    range_start = 1
    range_end = 25
    default = 5


class ExtraDraws(Range):
    """Bingo Draws added on top of the ones needed to call the whole board, to make the game easier.

    A board of 100 numbers needs 100 balls. With 10 extra draws the multiworld has 110, so you can finish without
    finding 10 of them. They take the place of Confetti: there is room for as many as your Starting Balls, plus one
    for each row and column when Line Checks is on. Any above that are left out."""
    display_name = "Extra Draws"
    range_start = 0
    range_end = 45
    default = 0


@dataclass
class BingoOptions(PerGameCommonOptions):
    max_number: MaxNumber
    goal: Goal
    goal_lines: GoalLines
    line_checks: LineChecks
    starting_balls: StartingBalls
    extra_draws: ExtraDraws
    start_inventory_from_pool: StartInventoryPool


option_groups = [
    OptionGroup("Board", [MaxNumber, LineChecks, StartingBalls, ExtraDraws]),
    OptionGroup("Goal", [Goal, GoalLines]),
]
