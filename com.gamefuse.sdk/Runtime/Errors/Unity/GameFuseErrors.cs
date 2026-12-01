using System;
using System.Collections.Generic;

namespace GameFuse
{
    /// <summary>Class <c>GameFuseErrors</c> sends your game's errors, exceptions and crashes to the
    /// Errors tab of your game on GameFuse.
    /// <code>
    /// GameFuseErrors.CatchErrors();
    /// </code>
    /// It needs your game id and API key: a GameFuseSettings asset in a Resources folder, or
    /// GameFuseSettings.Configure(gameId, gameApiKey). Nothing has to be added to a scene.
    /// See https://docs.gamefuse.co/Errors/overview/</summary>
    public static class GameFuseErrors
    {
        /// <summary>Call once at start, on the main thread. Catches uncaught exceptions, and logged
        /// errors (Debug.LogError, asserts) unless captureLoggedErrors is false. It may be called
        /// before the game id and API key are set (events wait until they are known). release
        /// defaults to Application.version.</summary>
        public static void CatchErrors(string release = null, bool captureLoggedErrors = true)
        {
            GameFuseErrorsUnity.CatchErrors(release, captureLoggedErrors);
        }

        /// <summary>Sends an exception you caught yourself to GameFuse (level "error"), with optional
        /// extra details. Works without CatchErrors.</summary>
        public static void SendError(Exception exception, Dictionary<string, object> context = null)
        {
            GameFuseErrorsUnity.SendError(exception, context);
        }

        /// <summary>Sends an error message to GameFuse (level "error"), with optional extra details.
        /// Works without CatchErrors.</summary>
        public static void SendError(string message, Dictionary<string, object> context = null)
        {
            GameFuseErrorsUnity.SendError(message, context);
        }
    }
}
