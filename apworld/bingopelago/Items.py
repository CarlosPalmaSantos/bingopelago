from BaseClasses import Item, ItemClassification

GAME_NAME = "Bingopelago"

BINGO_DRAW = "Bingo Draw"
CONFETTI = "Confetti"

# These IDs are part of the contract with the client (Bingopelago.Core/Ids.cs). Never renumber them.
item_name_to_id: dict[str, int] = {
    BINGO_DRAW: 1,
    CONFETTI: 2,
}

item_classifications: dict[str, ItemClassification] = {
    BINGO_DRAW: ItemClassification.progression,
    CONFETTI: ItemClassification.filler,
}


class BingoItem(Item):
    game = GAME_NAME
