using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Звук — порт audio_manager.gd: 8 голосов для коротких звуков, музыка, мотор транспорта, шаги.</summary>
    public sealed class AudioManager : MonoBehaviour
    {
        const int PoolSize = 8;
        static readonly Dictionary<string, float> EventVolumes = new Dictionary<string, float>
        {
            { "footstep", -11f }, { "order_accept", -9f }, { "pickup", -9f }, { "delivery", -10f }, { "level_up", -10f },
            { "purchase", -9f }, { "ui_click", -13f }, { "aircraft_fire", -12f }, { "aircraft_hit", -9f },
        };
        static readonly string[] AudioNames =
        {
            "footstep", "order_accept", "pickup", "delivery", "level_up", "purchase", "ui_click",
            "scooter_engine", "car_engine", "airplane_engine", "music", "aircraft_fire", "aircraft_hit",
        };

        public float MasterVolume = 1f;
        public float MusicVolume = 0.35f;
        public float SfxVolume = 0.8f;

        readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        readonly List<AudioSource> _oneShots = new List<AudioSource>();
        readonly List<string> _slotEvents = new List<string>();
        readonly List<int> _slotSerials = new List<int>();
        readonly List<float> _slotDb = new List<float>();
        int _serial;
        AudioSource _music;
        AudioSource _engine;
        string _engineType = "";
        float _engineDb = -17f;
        bool _gameplayActive;
        bool _paused;
        CourierController _player;
        VehicleController _vehicle;
        Vector3 _lastStep;
        bool _stepValid;
        float _stepDistance;
        bool _footstepAlternate;

        public static AudioManager Create()
        {
            var go = new GameObject("AudioManager");
            var manager = go.AddComponent<AudioManager>();
            manager.Initialize();
            return manager;
        }

        static float Linear(float db)
        {
            return Mathf.Pow(10f, db / 20f);
        }

        void Initialize()
        {
            foreach (string name in AudioNames)
            {
                AudioClip clip = Resources.Load<AudioClip>("Audio/" + name);
                if (clip != null)
                {
                    _clips[name] = clip;
                }
            }
            for (int index = 0; index < PoolSize; index++)
            {
                var source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.ignoreListenerPause = true;
                _oneShots.Add(source);
                _slotEvents.Add("");
                _slotSerials.Add(0);
                _slotDb.Add(0f);
            }
            _music = gameObject.AddComponent<AudioSource>();
            _music.playOnAwake = false;
            _music.loop = true;
            _music.ignoreListenerPause = true;
            AudioClip music;
            if (_clips.TryGetValue("music", out music))
            {
                _music.clip = music;
                _music.Play();
            }
            var engineObject = new GameObject("Engine");
            engineObject.transform.SetParent(transform, false);
            _engine = engineObject.AddComponent<AudioSource>();
            _engine.playOnAwake = false;
            _engine.loop = true;
            _engine.spatialBlend = 1f;
            _engine.rolloffMode = AudioRolloffMode.Linear;
            _engine.minDistance = 10f;
            _engine.maxDistance = 75f;
            ApplyVolumes();
        }

        public void SetVolumes(float master, float music, float sfx)
        {
            MasterVolume = Mathf.Clamp01(master);
            MusicVolume = Mathf.Clamp01(music);
            SfxVolume = Mathf.Clamp01(sfx);
            ApplyVolumes();
        }

        void ApplyVolumes()
        {
            AudioListener.volume = MasterVolume;
            if (_music != null)
            {
                _music.volume = Linear(-9f) * MusicVolume;
            }
            for (int index = 0; index < _oneShots.Count; index++)
            {
                _oneShots[index].volume = Linear(_slotDb[index]) * SfxVolume;
            }
            if (_engine != null)
            {
                _engine.volume = Linear(_engineDb) * SfxVolume;
            }
        }

        public bool Play(string eventName)
        {
            float db;
            AudioClip clip;
            if (!EventVolumes.TryGetValue(eventName, out db) || !_clips.TryGetValue(eventName, out clip))
            {
                return false;
            }
            if (eventName == "footstep" && !CanWalk())
            {
                return false;
            }
            int index = AvailableSlot(eventName);
            if (index < 0)
            {
                return false;
            }
            AudioSource voice = _oneShots[index];
            voice.Stop();
            voice.clip = clip;
            _slotDb[index] = db;
            voice.volume = Linear(db) * SfxVolume;
            voice.pitch = 1f;
            if (eventName == "footstep")
            {
                voice.pitch = _footstepAlternate ? 0.96f : 1.04f;
                _footstepAlternate = !_footstepAlternate;
            }
            _serial++;
            _slotEvents[index] = eventName;
            _slotSerials[index] = _serial;
            voice.Play();
            return true;
        }

        public void SetContext(bool gameplayActive, bool paused, CourierController player, VehicleController vehicle)
        {
            bool changed = _player != player;
            _gameplayActive = gameplayActive;
            _paused = paused;
            _player = player;
            _vehicle = vehicle;
            if (changed || !CanWalk())
            {
                StopFootsteps();
            }
        }

        public void StopGameplay()
        {
            _gameplayActive = false;
            _player = null;
            _vehicle = null;
            StopFootsteps();
            StopEngine();
        }

        void Update()
        {
            float delta = Time.unscaledDeltaTime;
            SyncEngine(delta);
            UpdateFootsteps(Time.deltaTime);
        }

        bool CanWalk()
        {
            if (!_gameplayActive || _paused || _player == null || !_player.ControlsEnabled || _player.IsRiding)
            {
                return false;
            }
            Vector3 velocity = _player.Velocity;
            return _player.Grounded && new Vector2(velocity.x, velocity.z).magnitude > 0.2f;
        }

        void UpdateFootsteps(float delta)
        {
            if (!CanWalk())
            {
                StopFootsteps();
                return;
            }
            Vector3 position = _player.GamePosition;
            if (!_stepValid)
            {
                _lastStep = position;
                _stepValid = true;
                return;
            }
            float displacement = new Vector2(position.x - _lastStep.x, position.z - _lastStep.z).magnitude;
            _lastStep = position;
            Vector3 velocity = _player.Velocity;
            float speed = new Vector2(velocity.x, velocity.z).magnitude;
            if (!GS.Finite(displacement) || displacement > Mathf.Max(0.9f, speed * delta * 2f + 0.2f))
            {
                _stepDistance = 0f;
                return;
            }
            if (displacement < 0.0005f)
            {
                StopFootsteps();
                return;
            }
            _stepDistance += displacement;
            float stride = speed > 4.6f ? 2.65f : 1.9f;
            if (_stepDistance >= stride)
            {
                _stepDistance = Mathf.Repeat(_stepDistance, stride);
                Play("footstep");
            }
        }

        void StopFootsteps()
        {
            _stepValid = false;
            _stepDistance = 0f;
            for (int index = 0; index < _oneShots.Count; index++)
            {
                if (_slotEvents[index] == "footstep" && _oneShots[index].isPlaying)
                {
                    _oneShots[index].Stop();
                }
            }
        }

        string MountedMotorType()
        {
            if (!_gameplayActive || _paused || _player == null || _vehicle == null)
            {
                return "";
            }
            if (!_player.ControlsEnabled || !_vehicle.ControlsEnabled || !_vehicle.Occupied || _player.RidingVehicle != _vehicle)
            {
                return "";
            }
            string type = _vehicle.Id;
            return type == "scooter" || type == "car" || type == "airplane" ? type : "";
        }

        void SyncEngine(float delta)
        {
            string type = MountedMotorType();
            AudioClip clip;
            if (type.Length == 0 || !_clips.TryGetValue(type + "_engine", out clip))
            {
                StopEngine();
                return;
            }
            _engine.transform.position = _vehicle.transform.position + Vector3.up * 0.65f;
            if (type != _engineType || !_engine.isPlaying)
            {
                _engine.Stop();
                _engine.clip = clip;
                _engineType = type;
                _engine.pitch = 0.82f;
                _engine.Play();
            }
            float maximum = Mathf.Max(0.01f, _vehicle.Definition.MaxSpeed);
            float ratio = Mathf.Clamp01(Mathf.Abs(_vehicle.Speed) / maximum);
            float target = 0.82f + ratio * (type == "scooter" ? 0.92f : 0.72f);
            _engine.pitch = Mathf.Lerp(_engine.pitch, target, 1f - Mathf.Exp(-8f * Mathf.Max(0f, delta)));
            _engineDb = -17f + ratio * 5f;
            _engine.volume = Linear(_engineDb) * SfxVolume;
        }

        void StopEngine()
        {
            if (_engine != null)
            {
                _engine.Stop();
            }
            _engineType = "";
        }

        int AvailableSlot(string eventName)
        {
            for (int index = 0; index < _oneShots.Count; index++)
            {
                if (!_oneShots[index].isPlaying)
                {
                    return index;
                }
            }
            if (eventName == "footstep")
            {
                return -1;
            }
            int oldest = 0;
            for (int index = 1; index < _oneShots.Count; index++)
            {
                if (_slotSerials[index] < _slotSerials[oldest])
                {
                    oldest = index;
                }
            }
            return oldest;
        }
    }
}
