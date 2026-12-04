using Hitbox.Code.Python.PocketPy;
using UnityEditor;

namespace Hitbox.Code.Python.Editor
{
    /// <summary>
    /// Gives a Python script that is taking a long time a progress bar with a Cancel button.
    /// </summary>
    /// <remarks>
    /// A script runs on the Editor's main thread, so while it runs nothing in the Editor
    /// answers: no button in a window can stop it. The interpreter does call back a few times
    /// a second, and a progress bar shown from that call can be cancelled. Without this, a
    /// script with a loop that never ends, run from an Editor panel where it has no time
    /// limit, could only be stopped by ending the Unity process.
    /// </remarks>
    [InitializeOnLoad]
    internal static class PythonRunProgress
    {
        #region Fields

        // A script that finishes sooner than this never shows the bar.
        private const long ShowAfterMs = 700;

        private static bool _shown;

        #endregion

        #region Methods

        private static bool OnTick(long elapsedMs)
        {
            if (elapsedMs < ShowAfterMs) return false;

            _shown = true;

            // No way to know how far along a script is; the bar only says that it is alive.
            float seconds = elapsedMs / 1000f;
            float progress = seconds / (seconds + 10f);

            return EditorUtility.DisplayCancelableProgressBar("Running Python", $"The script has been running for {seconds:0} s. Cancel stops it.", progress);
        }

        private static void OnRunFinished()
        {
            if (!_shown) return;

            _shown = false;

            EditorUtility.ClearProgressBar();
        }

        #endregion

        #region Constructors

        static PythonRunProgress()
        {
            PocketPyServices.Tick = OnTick;

            PocketPyServices.RunFinished -= OnRunFinished;
            PocketPyServices.RunFinished += OnRunFinished;
        }

        #endregion
    }
}
