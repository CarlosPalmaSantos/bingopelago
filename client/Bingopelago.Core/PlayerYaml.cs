namespace Bingopelago.Core;

/// <summary>Writes the player file that Archipelago needs to generate a game.</summary>
public static class PlayerYaml
{
    public const int MaxNameLength = 16; // Archipelago cuts longer names

    /// <summary>Extra draws take the place of Confetti, so there is only room for as many as there would be.</summary>
    public static int MaxExtraDraws(int maxNumber, bool lineChecks, int startingBalls) =>
        startingBalls + (lineChecks ? BoardLine.ForBoard(maxNumber).Count : 0);

    /// <summary>Throws <see cref="FormatException"/> with a message for the player when the options are not valid.</summary>
    public static string Create(string name, int maxNumber, GoalType goal, int goalLines, bool lineChecks, int startingBalls, int extraDraws = 0)
    {
        name = name.Trim();
        if (name.Length == 0) throw new FormatException("Write a player name.");
        if (name.Length > MaxNameLength) throw new FormatException($"The name can have up to {MaxNameLength} characters.");
        if (name.Any(char.IsControl)) throw new FormatException("The name has characters that cannot be used.");
        if (name.Equals("Archipelago", StringComparison.OrdinalIgnoreCase)) throw new FormatException("Archipelago reserves that name.");
        if (maxNumber is < Ids.MinNumber or > Ids.MaxNumber)
            throw new FormatException($"The highest number must be between {Ids.MinNumber} and {Ids.MaxNumber}.");
        if (startingBalls is < 1 or > 25) throw new FormatException("Starting balls must be between 1 and 25.");
        var lines = BoardLine.ForBoard(maxNumber).Count;
        if (goal == GoalType.Lines && (goalLines < 1 || goalLines > lines))
            throw new FormatException($"A board of {maxNumber} numbers has {lines} lines. Choose between 1 and {lines}.");

        var room = MaxExtraDraws(maxNumber, lineChecks, startingBalls);
        if (extraDraws < 0 || extraDraws > room) throw new FormatException($"With these options there is room for up to {room} extra draws.");

        // Quoted, because names such as "yes", "123" or "a: b" mean something else in YAML.
        // Braces are doubled because Archipelago treats {number} and similar as placeholders.
        var quoted = "'" + name.Replace("'", "''").Replace("{", "{{").Replace("}", "}}") + "'";
        var goalText = goal == GoalType.Lines ? $"lines\n  goal_lines: {goalLines}" : "complete_all";
        return $"""
            name: {quoted}
            description: Created with the Bingopelago app
            game: {Ids.GameName}
            requires:
              version: 0.6.4
            {Ids.GameName}:
              max_number: {maxNumber}
              goal: {goalText}
              line_checks: {(lineChecks ? "true" : "false")}
              starting_balls: {startingBalls}
              extra_draws: {extraDraws}

            """.ReplaceLineEndings("\n");
    }

    public static string FileName(string name)
    {
        var invalid = "<>:\"/\\|?*".ToCharArray();
        var clean = new string(name.Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return (clean.Length == 0 ? "player" : clean) + ".yaml";
    }
}
