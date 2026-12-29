#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
using UnityEngine;

namespace KotobaLink
{
    /// <summary>
    /// The link to the web page that hosts the game: a store's app pauses, resumes and closes the game through
    /// its page, which sends those here by name.
    /// </summary>
    public sealed class WebHost : MonoBehaviour
    {
        [DllImport("__Internal")] private static extern void KotobaWebQuit();
        [DllImport("__Internal")] private static extern void KotobaWebReady();
        [DllImport("__Internal")] private static extern void KotobaWebCount(string name);

        private static bool paused, silent;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            var host = new GameObject("WebHost");
            DontDestroyOnLoad(host);
            host.AddComponent<WebHost>();
            KotobaWebReady();
        }

        /// <summary>The game chose to close: the page tells the store's app.</summary>
        public static void Quit()
        {
            PlayerPrefs.Save();
            KotobaWebQuit();
        }

        /// <summary>Counts one anonymous event, such as a game started, on the page's visit counter.</summary>
        public static void Count(string name) => KotobaWebCount(name);

        // Sent by the page.
        public void Pause() { paused = true; Apply(); }
        public void Resume() { paused = false; Apply(); }
        public void Silent(int on) { silent = on != 0; Apply(); }
        public void Save() => PlayerPrefs.Save();

        public void Back()
        {
            var screen = FindAnyObjectByType<KotobaScreen>();
            if (screen)
                screen.BackPressed();
        }

        private static void Apply()
        {
            AudioListener.pause = paused;
            AudioListener.volume = paused || silent ? 0 : 1;
        }
    }
}
#endif
