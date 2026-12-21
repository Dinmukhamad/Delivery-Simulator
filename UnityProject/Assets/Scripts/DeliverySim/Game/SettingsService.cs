using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DeliverySim
{
    public sealed class GameSettings
    {
        public int Width = 1280;
        public int Height = 720;
        public bool Fullscreen;
        public string Quality = "medium";
        public bool VSync = true;
        public float MasterVolume = 1f;
        public float MusicVolume = 0.35f;
        public float SfxVolume = 0.8f;
        public float MouseSensitivity = 1f;

        public GameSettings Clone()
        {
            return (GameSettings)MemberwiseClone();
        }

        public bool DisplayDiffers(GameSettings other)
        {
            return Width != other.Width || Height != other.Height || Fullscreen != other.Fullscreen;
        }
    }

    /// <summary>Настройки — порт settings_service.gd: экранные изменения подтверждаются в течение 15 секунд.</summary>
    public sealed class SettingsService
    {
        public const float PreviewSeconds = 15f;
        static readonly Vector2Int[] Resolutions = { new Vector2Int(960, 540), new Vector2Int(1280, 720), new Vector2Int(1600, 900), new Vector2Int(1920, 1080), new Vector2Int(2560, 1440) };

        public string LastError = "";
        public string LoadNotice = "";
        public GameSettings Values = new GameSettings();
        GameSettings _preview;
        float _previewDeadline;
        Light _sun;
        CourierController _player;
        AudioManager _audio;

        static string StoragePath { get { return Path.Combine(Application.persistentDataPath, "settings.json"); } }

        public void Initialize(Light sun, CourierController player, AudioManager audio)
        {
            _sun = sun;
            _player = player;
            _audio = audio;
            Values = Sanitize(LoadValues());
            ApplyRuntime(Values);
        }

        public List<Vector2Int> SupportedResolutions()
        {
            var result = new List<Vector2Int>();
            Resolution screen = Screen.currentResolution;
            foreach (Vector2Int resolution in Resolutions)
            {
                if (screen.width <= 0 || (resolution.x <= screen.width && resolution.y <= screen.height))
                {
                    result.Add(resolution);
                }
            }
            if (result.Count == 0)
            {
                result.Add(new Vector2Int(Mathf.Max(320, screen.width), Mathf.Max(240, screen.height)));
            }
            return result;
        }

        public GameSettings Sanitize(GameSettings source)
        {
            GameSettings result = source.Clone();
            List<Vector2Int> resolutions = SupportedResolutions();
            Vector2Int preferred = resolutions.Contains(new Vector2Int(1280, 720)) ? new Vector2Int(1280, 720) : resolutions[resolutions.Count - 1];
            if (!resolutions.Contains(new Vector2Int(result.Width, result.Height)))
            {
                result.Width = preferred.x;
                result.Height = preferred.y;
            }
            if (result.Quality != "low" && result.Quality != "medium" && result.Quality != "high")
            {
                result.Quality = "medium";
            }
            result.MasterVolume = Safe(result.MasterVolume, 1f, 0f, 1f);
            result.MusicVolume = Safe(result.MusicVolume, 0.35f, 0f, 1f);
            result.SfxVolume = Safe(result.SfxVolume, 0.8f, 0f, 1f);
            result.MouseSensitivity = Safe(result.MouseSensitivity, 1f, 0.2f, 3f);
            return result;
        }

        static float Safe(float value, float fallback, float minimum, float maximum)
        {
            return GS.Finite(value) ? Mathf.Clamp(value, minimum, maximum) : fallback;
        }

        /// <summary>true — изменён экран, нужно подтверждение.</summary>
        public bool ApplyCandidate(GameSettings candidate)
        {
            LastError = "";
            if (HasPendingPreview)
            {
                CancelPreview();
            }
            GameSettings next = Sanitize(candidate);
            ApplyRuntime(next);
            if (next.DisplayDiffers(Values))
            {
                _preview = next;
                _previewDeadline = Time.unscaledTime + PreviewSeconds;
                return true;
            }
            if (!SaveValues(next))
            {
                ApplyRuntime(Values);
                return false;
            }
            Values = next;
            return false;
        }

        public bool ConfirmPreview()
        {
            if (!HasPendingPreview)
            {
                return false;
            }
            LastError = "";
            if (PreviewSecondsRemaining <= 0f || !SaveValues(_preview))
            {
                CancelPreview();
                return false;
            }
            Values = _preview;
            _preview = null;
            return true;
        }

        public void CancelPreview()
        {
            if (!HasPendingPreview)
            {
                return;
            }
            _preview = null;
            ApplyRuntime(Values);
        }

        public bool HasPendingPreview { get { return _preview != null; } }

        public float PreviewSecondsRemaining
        {
            get { return HasPendingPreview ? Mathf.Max(0f, _previewDeadline - Time.unscaledTime) : 0f; }
        }

        /// <summary>Вызывается каждый кадр: истёкшее подтверждение откатывает экран. true — откат произошёл.</summary>
        public bool Tick()
        {
            if (HasPendingPreview && PreviewSecondsRemaining <= 0f)
            {
                CancelPreview();
                return true;
            }
            return false;
        }

        void ApplyRuntime(GameSettings values)
        {
            QualitySettings.antiAliasing = values.Quality == "low" ? 0 : (values.Quality == "high" ? 4 : 2);
            if (_sun != null)
            {
                _sun.shadows = values.Quality == "low" ? LightShadows.None : LightShadows.Soft;
            }
            if (_audio != null)
            {
                _audio.SetVolumes(values.MasterVolume, values.MusicVolume, values.SfxVolume);
            }
            if (_player != null)
            {
                _player.SetSensitivity(values.MouseSensitivity);
            }
            QualitySettings.vSyncCount = values.VSync ? 1 : 0;
            if (!Application.isEditor)
            {
                Screen.SetResolution(values.Width, values.Height, values.Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
            }
        }

        GameSettings LoadValues()
        {
            var result = new GameSettings();
            try
            {
                if (!File.Exists(StoragePath))
                {
                    return result;
                }
                var data = MiniJson.Parse(File.ReadAllText(StoragePath)) as Dictionary<string, object>;
                if (data == null)
                {
                    LoadNotice = "Файл настроек повреждён. Загружены настройки по умолчанию.";
                    return result;
                }
                result.Width = (int)Cfg.Num(Cfg.Get(data, "resolution_width"), result.Width);
                result.Height = (int)Cfg.Num(Cfg.Get(data, "resolution_height"), result.Height);
                result.Fullscreen = Cfg.B(data, "fullscreen", result.Fullscreen);
                result.VSync = Cfg.B(data, "vsync", result.VSync);
                result.Quality = Cfg.S(data, "quality", result.Quality).Trim().ToLowerInvariant();
                result.MasterVolume = Cfg.F(data, "master_volume", result.MasterVolume);
                result.MusicVolume = Cfg.F(data, "music_volume", result.MusicVolume);
                result.SfxVolume = Cfg.F(data, "sfx_volume", result.SfxVolume);
                result.MouseSensitivity = Cfg.F(data, "mouse_sensitivity", result.MouseSensitivity);
            }
            catch (System.Exception)
            {
                LoadNotice = "Не удалось прочитать настройки. Загружены настройки по умолчанию.";
            }
            return result;
        }

        bool SaveValues(GameSettings values)
        {
            try
            {
                var data = new Dictionary<string, object>
                {
                    { "resolution_width", values.Width }, { "resolution_height", values.Height }, { "fullscreen", values.Fullscreen },
                    { "quality", values.Quality }, { "vsync", values.VSync }, { "master_volume", values.MasterVolume },
                    { "music_volume", values.MusicVolume }, { "sfx_volume", values.SfxVolume }, { "mouse_sensitivity", values.MouseSensitivity },
                };
                string temporary = StoragePath + ".tmp";
                File.WriteAllText(temporary, MiniJson.Serialize(data));
                if (File.Exists(StoragePath))
                {
                    File.Delete(StoragePath);
                }
                File.Move(temporary, StoragePath);
                return true;
            }
            catch (System.Exception)
            {
                LastError = "Не удалось сохранить настройки: проверьте доступ к папке сохранений.";
                return false;
            }
        }
    }
}
