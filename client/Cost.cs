using System.Diagnostics;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// Measures in every raid what the mod costs: its own work per frame, and how fast the game runs with and without hunters on the map.
/// One line in the log when the raid is over, so nobody has to guess.
/// </summary>
internal static class Cost
{
    private sealed class Part
    {
        public int Frames;
        public double Seconds;
        public double Own;
    }

    private static ManualLogSource _log = null!;
    private static bool _runs;
    private static Part _alone = new();
    private static Part _hunted = new();
    private static double _worst;
    private static int _long;

    public static void Enable(ManualLogSource log) => _log = log;

    public static void RaidStarted()
    {
        _runs = true;
        _alone = new Part();
        _hunted = new Part();
        _worst = 0;
        _long = 0;
    }

    /// <summary>After everything the mod does in a frame, with the time from before it.</summary>
    public static void Frame(long before)
    {
        if (!_runs)
        {
            return;
        }

        var own = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
        if (!Singleton<GameWorld>.Instantiated)
        {
            _runs = false;
            _log.LogInfo(
                $"This raid: the mod's own work took {Own(_alone)} without hunters and {Own(_hunted)} with them, {_worst:0.0} ms at most, over 5 ms in {_long} frames. "
                    + $"The game ran at {Speed(_alone)} without hunters and {Speed(_hunted)} with them"
            );
            return;
        }

        var time = Time.unscaledDeltaTime;
        if (time > 0.5f)
        {
            // Loading, or the game was in the background
            return;
        }

        var part = StalkPatches.Hunting ? _hunted : _alone;
        part.Frames++;
        part.Seconds += time;
        part.Own += own;
        _worst = Math.Max(_worst, own);
        if (own > 5)
        {
            _long++;
        }
    }

    private static string Own(Part part) => part.Frames == 0 ? "nothing" : $"{part.Own / part.Frames:0.000} ms a frame";

    private static string Speed(Part part) => part.Frames == 0 ? "no time" : $"{part.Frames / part.Seconds:0} fps for {part.Seconds:0} s";
}
