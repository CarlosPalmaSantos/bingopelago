using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Bingopelago.Core;

/// <summary>
/// Same algorithm as the APWorld's Generation.py. Real games use the order received in slot_data;
/// this one is for mock sessions.
/// </summary>
public static class DrawOrder
{
    public static int[] Create(string seedText, int maxNumber)
    {
        var state = BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(seedText)));
        var order = Enumerable.Range(1, maxNumber).ToArray();
        for (var i = maxNumber - 1; i > 0; i--)
        {
            var j = (int)(Next(ref state) % (ulong)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
    }

    private static ulong Next(ref ulong state) // SplitMix64
    {
        state = unchecked(state + 0x9E3779B97F4A7C15);
        var z = state;
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EB);
        return z ^ (z >> 31);
    }
}
