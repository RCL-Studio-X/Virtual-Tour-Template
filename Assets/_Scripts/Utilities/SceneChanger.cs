using UnityEngine;

namespace StudioXRCL.VirtualTour.Utilities
{
    /// <summary>
    /// A utility class for changing scenes in Unity.
    /// </summary>
    public class SceneChanger : MonoBehaviour
    {
        /// <summary>
        /// Changes the current scene to the specified scene name.
        /// </summary>
        /// <param name="sceneName"></param>
        public static void ChangeScene(string sceneName)
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene(sceneName);
        }
    }
}
