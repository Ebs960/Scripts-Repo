using UnityEngine;

/// <summary>
/// Decides how much of a frame the map may take while it is being built: most of it behind the loading screen,
/// where nobody can move the camera, and little during play.
/// </summary>
public static class MapWork
{
    private const float LoadingFrameSeconds = 0.07f;
    private static int _frame = -1;
    private static float _since;

    /// <summary>When the last piece of the map was finished. Shows whether the work still gets anywhere.</summary>
    public static float LastActivity { get; private set; }

    public static bool BehindLoadingScreen =>
        LoadingPanelController.Instance != null && LoadingPanelController.Instance.IsAnyLoadingVisible;

    /// <summary>Call after every piece. True when the rest should wait for the next frame.</summary>
    public static bool Pause(ref int done, int perFrame)
    {
        LastActivity = Time.realtimeSinceStartup;
        if (_frame != Time.frameCount)
        {
            _frame = Time.frameCount;
            _since = LastActivity;
        }
        done++;
        if (BehindLoadingScreen ? LastActivity - _since < LoadingFrameSeconds : done < perFrame) return false;
        done = 0;
        return true;
    }
}
