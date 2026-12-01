using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameFuse
{
    /// <summary>Class <c>GameFuseErrorPump</c> runs the error queue of GameFuseErrors.CatchErrors and
    /// GameFuseErrors.SendError on Unity's main thread: it saves new events and sends them in batches.
    /// It is created for you (hidden, survives scene loads); you never add it yourself.</summary>
    public class GameFuseErrorPump : MonoBehaviour
    {
        private void OnEnable()
        {
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        private void OnDisable()
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            GameFuseErrorsUnity.SceneChanged(next.name);
        }

        private void Update()
        {
            GameFuseErrorsUnity.Tick();
        }

        private void OnApplicationPause(bool paused)
        {
            // Mobile: the game may be killed while in the background.
            if (paused) GameFuseErrorsUnity.SaveNow();
        }
    }
}
