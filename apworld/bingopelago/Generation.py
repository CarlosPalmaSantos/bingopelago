"""Deterministic draw order.

The client has the same algorithm (Bingopelago.Core/DrawOrder.cs). In a real game it always uses the order
sent in slot_data; it only generates its own for mock sessions. shared/test_vectors.json checks that both agree.
"""
import hashlib

_MASK = (1 << 64) - 1


class SplitMix64:
    def __init__(self, seed_text: str) -> None:
        self.state = int.from_bytes(hashlib.sha256(seed_text.encode("utf-8")).digest()[:8], "big")

    def next(self) -> int:
        self.state = (self.state + 0x9E3779B97F4A7C15) & _MASK
        z = self.state
        z = ((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9) & _MASK
        z = ((z ^ (z >> 27)) * 0x94D049BB133111EB) & _MASK
        return z ^ (z >> 31)


def create_draw_order(seed_text: str, max_number: int) -> list[int]:
    """Fisher-Yates shuffle of 1..max_number."""
    rng = SplitMix64(seed_text)
    order = list(range(1, max_number + 1))
    for i in range(max_number - 1, 0, -1):
        j = rng.next() % (i + 1)
        order[i], order[j] = order[j], order[i]
    return order
