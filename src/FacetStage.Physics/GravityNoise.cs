#nullable enable
using System.Numerics;

namespace FacetStage.Physics;

/// <summary>
/// ノイズ付加 of MMD's gravity. By the recording "noise" it is no trembling: MMD chooses another pull now and then and keeps it for five seconds and a half, with
/// a strength of the acceleration and up to ten times the number, and each of the three numbers of the direction up to 0.1 more or less. The usual tenfold of the acceleration is not in it, so with a small number
/// the pull is far weaker than without noise, a tenth of it with 0. That is copied, as projects are made to look right with it.
/// <para>
/// MMD's own two films of one project are not alike. Here all hangs on the project and on the number of the step only, so that each film of a project is the same.
/// </para>
/// </summary>
public static class GravityNoise
{
    /// <summary>
    /// How many steps of 1/60 second a choice lasts. MMD's lasted 163 to 171 of the pictures of a film with 30 a second. Decided by us, as only such films were recorded: that it is time, 5.5 seconds, and not a number
    /// of pictures.
    /// </summary>
    public const int StepsEach = 330;

    private const float Beside = 0.1f, MostTimes = 10;

    /// <param name="gravity">The direction as it is entered, of any length.</param>
    /// <param name="strength">9.8 as on MMD's panel.</param>
    /// <param name="noise">The number of the noise.</param>
    /// <param name="step">Which step of physics it is: this alone says which choice counts.</param>
    /// <param name="seed">See <see cref="SeedOf"/>.</param>
    /// <returns>In units per second squared, as the engine wants it.</returns>
    public static Vector3 At(Vector3 gravity, float strength, int noise, long step, ulong seed)
    {
        var state = seed ^ Mixed((ulong)Math.DivRem(step, StepsEach).Quotient);
        var beside = new Vector3(Next(ref state), Next(ref state), Next(ref state));
        var way = gravity + (((beside * 2) - Vector3.One) * Beside);
        return way * (strength + (noise * MostTimes * Next(ref state)));
    }

    /// <summary>The same for the same words on every PC and with each start.</summary>
    public static ulong SeedOf(IEnumerable<string> names)
    {
        // FNV-1a
        var seed = 14695981039346656037;
        foreach (var name in names)
        {
            foreach (var letter in name)
            {
                seed = (seed ^ letter) * 1099511628211;
            }

            seed = (seed ^ 0x10000) * 1099511628211;    // no letter: where a name ends
        }

        return seed;
    }

    /// <returns>From 0 to less than 1, evenly.</returns>
    private static float Next(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15;
        return (Mixed(state) >> 40) / (float)(1 << 24);
    }

    /// <summary>SplitMix64: near numbers become far ones.</summary>
    private static ulong Mixed(ulong value)
    {
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EB;
        return value ^ (value >> 31);
    }
}
