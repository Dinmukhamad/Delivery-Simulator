using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Точка входа: создаёт город, курьера, интерфейс и запускает игру.
    /// Стоит в сцене Assets/Scenes/Main.unity; если открыта другая сцена, игра всё равно стартует при нажатии Play.
    /// </summary>
    public sealed class GameBootstrap : MonoBehaviour
    {
        static bool _started;

        void Awake()
        {
            Launch();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoLaunch()
        {
            if (Object.FindObjectOfType<GameBootstrap>() == null)
            {
                Launch();
            }
        }

        static void Launch()
        {
            if (_started)
            {
                return;
            }
            _started = true;
            // Камера и солнце строятся кодом — лишние объекты сцены по умолчанию убираем.
            foreach (Camera camera in Object.FindObjectsOfType<Camera>())
            {
                Object.Destroy(camera.gameObject);
            }
            foreach (Light light in Object.FindObjectsOfType<Light>())
            {
                if (light.type == LightType.Directional)
                {
                    Object.Destroy(light.gameObject);
                }
            }
            Application.targetFrameRate = 120;
            var root = new GameObject("DeliverySimulator");
            Object.DontDestroyOnLoad(root);
            root.AddComponent<GameController>().Boot();
        }
    }
}
