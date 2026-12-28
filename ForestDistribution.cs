using UnityEngine;

public static class ForestDistribution
{
    public static uint Hash(int seed, int tileIndex, int itemIndex)
    {
        unchecked
        {
            uint value = (uint)seed ^ ((uint)tileIndex * 0x9E3779B9u) ^ ((uint)itemIndex * 0x85EBCA6Bu);
            value ^= value >> 16;
            value *= 0x7FEB352Du;
            value ^= value >> 15;
            value *= 0x846CA68Bu;
            value ^= value >> 16;
            return value;
        }
    }

    public static float UnitValue(int seed, int tileIndex, int itemIndex)
    {
        return (Hash(seed, tileIndex, itemIndex) & 0x00FFFFFFu) / 16777216f;
    }

    public static int TreeCount(int minimum, int maximum, int seed, int tileIndex)
    {
        minimum = Mathf.Max(0, minimum);
        maximum = Mathf.Max(minimum, maximum);
        int range = maximum - minimum + 1;
        return minimum + (int)(Hash(seed, tileIndex, -1) % (uint)range);
    }
}
