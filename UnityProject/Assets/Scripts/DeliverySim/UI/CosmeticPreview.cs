using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// 3D-примерка стиля — порт cosmetic_preview.gd. Отдельный курьер стоит на подиуме далеко под городом,
    /// его снимает своя камера в текстуру; основная камера этот слой не видит.
    /// Камера включается только пока открыто окно стиля.
    /// </summary>
    public sealed class CosmeticPreview : MonoBehaviour
    {
        static readonly Vector3 Origin = new Vector3(0f, -1000f, 0f);

        public RenderTexture Texture { get; private set; }
        CourierController _courier;
        Camera _camera;
        Light _key;
        Light _fill;
        float _angle = -0.35f;
        string _appearanceKey = "";
        int _requestedFrame = -10;

        public static CosmeticPreview Create()
        {
            var go = new GameObject("CosmeticPreview");
            var preview = go.AddComponent<CosmeticPreview>();
            preview.Build();
            return preview;
        }

        void Build()
        {
            Texture = new RenderTexture(360, 440, 24, RenderTextureFormat.ARGB32);
            Texture.name = "CosmeticPreviewTexture";
            Texture.antiAliasing = 4;
            Texture.Create();

            _courier = CourierController.CreateRemote(Origin, "", 0);
            _courier.name = "PreviewCourier";
            _courier.SetViewDirection(_angle);
            ModelKit.SetLayerRecursively(_courier.gameObject, Layers.Preview);

            Transform podium = ModelKit.Node(transform, "PreviewPodium", Origin + new Vector3(0f, -0.055f, 0f));
            podium.gameObject.AddComponent<MeshFilter>().sharedMesh = MeshKit.Cylinder(0.75f, 0.82f, 0.1f, 32);
            podium.gameObject.AddComponent<MeshRenderer>().sharedMaterial = Mats.Lit(GS.Hex("d9d5c6"), 0.9f);
            podium.gameObject.layer = Layers.Preview;

            var cameraObject = new GameObject("PreviewCamera");
            cameraObject.transform.SetParent(transform, false);
            _camera = cameraObject.AddComponent<Camera>();
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = GS.Hex("eee8d9");
            _camera.cullingMask = 1 << Layers.Preview;
            _camera.fieldOfView = 31f;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 30f;
            _camera.targetTexture = Texture;
            _camera.enabled = false;
            cameraObject.transform.position = GS.U(Origin + new Vector3(3f, 1.8f, -4.2f));
            cameraObject.transform.LookAt(GS.U(Origin + new Vector3(0f, 1f, 0f)), Vector3.up);

            _key = MakeLight("PreviewKeyLight", new Vector3(-38f, -28f, 0f), Color.white, 1.1f);
            _fill = MakeLight("PreviewFillLight", new Vector3(-20f, 145f, 0f), GS.Hex("c4e3de"), 0.45f);
        }

        Light MakeLight(string name, Vector3 godotDegrees, Color color, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.rotation = GS.Euler(godotDegrees.x * Mathf.Deg2Rad, godotDegrees.y * Mathf.Deg2Rad, godotDegrees.z * Mathf.Deg2Rad);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << Layers.Preview;
            light.enabled = false;
            return light;
        }

        /// <summary>Вызывается из окна стиля каждый кадр, пока превью на экране.</summary>
        public void Request(Appearance appearance)
        {
            _requestedFrame = Time.frameCount;
            string key = appearance != null ? appearance.Key : "";
            if (key != _appearanceKey)
            {
                _appearanceKey = key;
                _courier.ApplyAppearance(appearance);
            }
            if (!_camera.enabled)
            {
                _camera.enabled = true;
                _key.enabled = true;
                _fill.enabled = true;
            }
        }

        public void RotateModel(float angle)
        {
            _angle += angle;
            _courier.SetViewDirection(_angle);
        }

        public void ShowBack(bool showing)
        {
            _angle = showing ? Mathf.PI - 0.3f : -0.35f;
            _courier.SetViewDirection(_angle);
        }

        void LateUpdate()
        {
            // Окно закрыто — камера и свет не работают.
            if (_camera.enabled && Time.frameCount - _requestedFrame > 2)
            {
                _camera.enabled = false;
                _key.enabled = false;
                _fill.enabled = false;
            }
        }

        void OnDestroy()
        {
            if (Texture != null)
            {
                Texture.Release();
            }
        }
    }
}
