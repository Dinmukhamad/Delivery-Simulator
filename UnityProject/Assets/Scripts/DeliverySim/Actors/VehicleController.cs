using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Транспорт курьера — порт vehicle_controller.gd. Движение кинематическое: свой «move_and_slide»
    /// на BoxCast по слою мира, физика и константы те же, что в Godot. Вся логика в игровых осях.
    /// </summary>
    public sealed class VehicleController : MonoBehaviour
    {
        public const float Gravity = 24f;
        public const float WorldBound = CityLayout.HALF_SIZE - 2.5f;
        const float Skin = 0.03f;

        public VehicleDef Definition;
        public bool Occupied { get; private set; }
        public bool ControlsEnabled { get; private set; }
        public float Speed;
        public float SpeedMultiplier = 1f;
        public bool IsCarrying { get; private set; }
        public event Action<float> Impact;

        Vector3 _velocity;
        float _yaw = Mathf.PI;
        bool _grounded = true;
        bool _onWall;
        bool _flightLifted;
        Vector3 _spawn;
        bool _spawnInitialized;
        BoxCollider _box;

        Transform _visual;
        Transform _rider;
        Transform _parcel;
        Transform _crank;
        Transform _propeller;
        readonly List<Transform> _wheels = new List<Transform>();
        readonly List<float> _wheelSpin = new List<float>();
        readonly List<Transform> _frontPivots = new List<Transform>();
        readonly List<float> _frontPivotYaw = new List<float>();
        readonly List<Transform> _upperLegs = new List<Transform>();
        readonly List<Transform> _lowerLegs = new List<Transform>();
        readonly List<Transform> _feet = new List<Transform>();
        readonly List<Material> _brakeLights = new List<Material>();
        readonly List<Color> _brakeColors = new List<Color>();
        Material[] _paint;
        Color[] _factoryPaint;
        string _paintKey = "";
        OutfitRig _outfit;
        float _wheelRadius = 0.43f;
        float _steering;
        float _lastVisualSpeed;
        float _pedalPhase;
        float _propellerSpeed;
        float _propellerAngle;
        float _visualPitch;
        float _visualBank;

        // Сеть: транспорт другого игрока без физики, догоняет позу от Host.
        public bool IsRemote { get; private set; }
        public int OwnerPeerId;
        public int Generation;
        public int CombatHealth = AircraftCombat.MaxHealth;
        Vector3 _targetPosition;
        float _targetYaw = Mathf.PI;
        bool _remoteGrounded = true;
        bool _remoteSteeringInitialized;
        WorldLabel _identityLabel;
        string _identityName = "";
        Transform _damageSmoke;
        readonly List<Transform> _damageSmokePuffs = new List<Transform>();
        float _damageSmokePhase;

        public bool IsAirplane { get { return Definition != null && Definition.IsAirplane; } }
        public bool Grounded { get { return IsRemote ? _remoteGrounded : _grounded; } }
        public Vector3 GameVelocity { get { return _velocity; } }
        public float Yaw { get { return _yaw; } }
        public Vector3 GamePosition { get { return GS.G(transform.position); } }
        public string Id { get { return Definition != null ? Definition.Id : "bicycle"; } }

        public static VehicleController Create(VehicleDef definition, Vector3 gamePosition, float yaw, Appearance appearance)
        {
            return Create(definition, gamePosition, yaw, appearance, false);
        }

        public static VehicleController Create(VehicleDef definition, Vector3 gamePosition, float yaw, Appearance appearance, bool remote)
        {
            var go = new GameObject((remote ? "RemoteVehicle_" : "Vehicle_") + definition.Id);
            go.layer = Layers.Vehicle;
            var vehicle = go.AddComponent<VehicleController>();
            vehicle.IsRemote = remote;
            vehicle.Definition = definition;
            vehicle._box = go.AddComponent<BoxCollider>();
            vehicle._box.size = definition.CollisionSize;
            vehicle._box.center = new Vector3(0f, definition.CollisionHeight * 0.5f, 0f);
            switch (definition.Id)
            {
                case "scooter": vehicle.BuildScooter(); break;
                case "car": vehicle.BuildCar(); break;
                case "airplane": vehicle.BuildAirplane(); break;
                default: vehicle.BuildBicycle(); break;
            }
            ModelKit.SetLayerRecursively(go, Layers.Vehicle);
            if (remote)
            {
                // Чужой транспорт виден, но ни с чем не сталкивается — как в Godot-версии.
                vehicle._box.enabled = false;
            }
            vehicle._identityLabel = WorldLabel.Create(go.transform, "", go.transform.position + Vector3.up * 1.9f, Quaternion.identity, 0.29f, Color.white, GS.Hex("182331"), true, 0f);
            vehicle._identityLabel.gameObject.SetActive(false);
            vehicle.ResetAt(gamePosition, yaw);
            vehicle.SetOccupied(false);
            if (appearance != null)
            {
                vehicle.ApplyAppearance(appearance);
            }
            vehicle.Animate(0f);
            return vehicle;
        }

        // --- Управление -------------------------------------------------------------------

        public void SetOccupied(bool value)
        {
            Occupied = value;
            if (!value)
            {
                SetControlsEnabled(false);
            }
            ModelKit.SetVisible(_rider, value);
            ModelKit.SetVisible(_parcel, IsCarrying && Occupied);
            UpdateIdentityLabel();
        }

        public void SetNetworkIdentity(string displayName)
        {
            _identityName = displayName ?? "";
            if (_identityLabel != null)
            {
                _identityLabel.Text = _identityName;
            }
            UpdateIdentityLabel();
        }

        void UpdateIdentityLabel()
        {
            if (_identityLabel == null)
            {
                return;
            }
            bool show = Occupied && _identityName.Length > 0;
            if (_identityLabel.gameObject.activeSelf != show)
            {
                _identityLabel.gameObject.SetActive(show);
            }
            float height;
            if (IsAirplane)
            {
                height = Occupied ? 3.1f : 2.6f;
            }
            else if (Id == "car")
            {
                height = IsCarrying && Occupied ? 2.3f : 1.9f;
            }
            else
            {
                height = Occupied ? 2.48f : 1.65f;
            }
            _identityLabel.transform.localPosition = new Vector3(0f, height, 0f);
        }

        /// <summary>Здоровье самолёта меняют только снимки Host; дым — украшение (порт set_combat_health).</summary>
        public void SetCombatHealth(int value)
        {
            CombatHealth = Mathf.Clamp(value, 0, AircraftCombat.MaxHealth);
            if (_damageSmoke != null)
            {
                ModelKit.SetVisible(_damageSmoke, CombatHealth > 0 && CombatHealth <= 50);
            }
        }

        public Dictionary<string, object> NetworkPose()
        {
            return new Dictionary<string, object>
            {
                { "position", NetCodec.Vec(GamePosition) }, { "yaw", (double)_yaw }, { "velocity", NetCodec.Vec(_velocity) }, { "grounded", Grounded },
            };
        }

        /// <summary>Состояние транспорта от Host (только для чужого транспорта).</summary>
        public void ApplyNetworkState(Dictionary<string, object> state)
        {
            if (!IsRemote)
            {
                return;
            }
            Vector3 value;
            if (NetCodec.TryVec(Cfg.Get(state, "position"), out value))
            {
                _targetPosition = value;
            }
            object yaw = Cfg.Get(state, "yaw");
            if (Cfg.IsNumber(yaw) && GS.Finite((float)Cfg.Num(yaw, 0)))
            {
                _targetYaw = (float)Cfg.Num(yaw, 0);
            }
            if (NetCodec.TryVec(Cfg.Get(state, "velocity"), out value))
            {
                _velocity = value;
            }
            if (Cfg.Get(state, "grounded") is bool)
            {
                _remoteGrounded = (bool)state["grounded"];
            }
            if (Cfg.Get(state, "occupied") is bool)
            {
                SetOccupied((bool)state["occupied"]);
            }
            if (Cfg.Get(state, "carrying") is bool)
            {
                SetCarrying((bool)state["carrying"]);
            }
        }

        void UpdateRemote(float delta)
        {
            Vector3 current = GamePosition;
            transform.position = GS.U(Vector3.Lerp(current, _targetPosition, 1f - Mathf.Exp(-18f * delta)));
            float previousYaw = _yaw;
            _yaw = GS.LerpAngle(_yaw, _targetYaw, 1f - Mathf.Exp(-14f * delta));
            transform.rotation = GS.Yaw(_yaw);
            if (IsAirplane && _remoteSteeringInitialized)
            {
                float turnDirection = Speed < -0.3f ? -1f : 1f;
                _steering = Mathf.Clamp(-GS.AngleDifference(previousYaw, _yaw) / (delta * Definition.SteerRate * turnDirection), -1f, 1f);
            }
            else if (_remoteSteeringInitialized && Mathf.Abs(Speed) > 0.3f)
            {
                _steering = Mathf.Clamp(-GS.AngleDifference(previousYaw, _yaw) / (delta * Definition.SteerRate * GS.SignF(Speed)), -1f, 1f);
            }
            else
            {
                _steering = 0f;
            }
            _remoteSteeringInitialized = true;
            Vector3 forward = new Vector3(-Mathf.Sin(_yaw), 0f, -Mathf.Cos(_yaw));
            Speed = Vector3.Dot(_velocity, forward);
            Animate(delta);
        }

        public void SetControlsEnabled(bool enabled)
        {
            ControlsEnabled = enabled && !IsRemote;
            if (!enabled)
            {
                Speed = 0f;
                _velocity.x = 0f;
                _velocity.z = 0f;
            }
        }

        public void SetCarrying(bool carrying)
        {
            IsCarrying = carrying;
            ModelKit.SetVisible(_parcel, carrying && Occupied);
            UpdateIdentityLabel();
        }

        public void ApplyAppearance(Appearance appearance)
        {
            if (_outfit != null)
            {
                _outfit.Apply(appearance);
            }
            ApplyPaint(appearance != null ? appearance.VehiclePaint : "factory");
        }

        public void ApplyPaint(string paintId)
        {
            if (_paint == null || paintId == _paintKey)
            {
                return;
            }
            Dictionary<string, string> palette = CosmeticCatalog.PaintPalette(paintId);
            for (int index = 0; index < _paint.Length; index++)
            {
                Color color = _factoryPaint[index];
                string html;
                if (paintId != "factory" && palette.TryGetValue(index == 0 ? "paint" : "trim", out html))
                {
                    GS.TryHex(html, out color);
                }
                _paint[index].color = color;
            }
            _paintKey = paintId;
        }

        public void ResetAt(Vector3 gamePosition, float yaw)
        {
            _spawn = gamePosition;
            _spawnInitialized = true;
            Teleport(gamePosition, yaw);
        }

        public void Teleport(Vector3 gamePosition, float yaw)
        {
            if (!GS.Finite(gamePosition))
            {
                return;
            }
            if (GS.Finite(yaw))
            {
                _yaw = yaw;
            }
            transform.SetPositionAndRotation(GS.U(gamePosition), GS.Yaw(_yaw));
            Speed = 0f;
            _velocity = Vector3.zero;
            _targetPosition = gamePosition;
            _targetYaw = _yaw;
            _flightLifted = IsAirplane && gamePosition.y > 0.65f;
            _grounded = !_flightLifted;
        }

        /// <summary>Самолёт можно покинуть только на земле, почти без вертикальной скорости.</summary>
        public bool CanDisembark()
        {
            if (!IsAirplane)
            {
                return true;
            }
            return Grounded && GamePosition.y <= 0.65f && Mathf.Abs(_velocity.y) <= 0.75f;
        }

        // --- Физика ---------------------------------------------------------------------------

        void Update()
        {
            float delta = Mathf.Min(Time.deltaTime, 0.05f);
            if (delta <= 0f)
            {
                return;
            }
            if (IsRemote)
            {
                UpdateRemote(delta);
                return;
            }
            if (!_spawnInitialized)
            {
                _spawn = GamePosition;
                _spawnInitialized = true;
            }
            _steering = 0f;
            VehicleDef d = Definition;
            if (Occupied && ControlsEnabled)
            {
                float throttle = Keys.Forward();
                float maxSpeed = d.MaxSpeed * SpeedMultiplier;
                bool handbrake = d.Id == "car" && Keys.Jump();
                if (handbrake)
                {
                    Speed = GS.MoveToward(Speed, 0f, d.Handbrake * delta);
                }
                else if (throttle > 0.01f)
                {
                    Speed = GS.MoveToward(Speed, maxSpeed * throttle, (Speed < 0f ? d.Braking : d.Acceleration) * delta);
                }
                else if (throttle < -0.01f)
                {
                    Speed = GS.MoveToward(Speed, d.ReverseSpeed * throttle, (Speed > 0f ? d.Braking : d.Acceleration) * delta);
                }
                else
                {
                    Speed = GS.MoveToward(Speed, 0f, 2.4f * delta);
                }
                _steering = Keys.Horizontal();
                float movingFactor = Mathf.Clamp01(Mathf.Abs(Speed) / 3f);
                float turnDirection = GS.SignF(Speed);
                if (IsAirplane && !_grounded)
                {
                    movingFactor = Mathf.Max(0.65f, movingFactor);
                    turnDirection = Speed < -0.3f ? -1f : 1f;
                }
                float nextYaw = _yaw - _steering * d.SteerRate * movingFactor * turnDirection * delta;
                if (RotationIsFree(nextYaw))
                {
                    _yaw = nextYaw;
                }
            }
            else
            {
                Speed = 0f;
            }
            Vector3 forward = new Vector3(-Mathf.Sin(_yaw), 0f, -Mathf.Cos(_yaw));
            _velocity.x = forward.x * Speed;
            _velocity.z = forward.z * Speed;
            if (IsAirplane && Occupied)
            {
                UpdateFlightVelocity(delta);
            }
            else if (!_grounded)
            {
                _velocity.y -= Gravity * delta;
            }
            else if (_velocity.y < 0f)
            {
                _velocity.y = -0.1f;
            }
            Vector3 incomingHorizontal = new Vector3(_velocity.x, 0f, _velocity.z);
            Vector3 incoming = _velocity;
            transform.rotation = GS.Yaw(_yaw);
            float strongest = MoveAndSlide(delta, incoming, incomingHorizontal);
            if (Occupied && ControlsEnabled && strongest > 0f && Impact != null)
            {
                Impact(strongest);
            }
            if (_onWall)
            {
                Speed = new Vector2(_velocity.x, _velocity.z).x * forward.x + _velocity.z * forward.z;
            }
            Vector2 limits = HorizontalLimits();
            Vector3 position = GamePosition;
            if (Mathf.Abs(position.x) > limits.x || Mathf.Abs(position.z) > limits.y)
            {
                position.x = Mathf.Clamp(position.x, -limits.x, limits.x);
                position.z = Mathf.Clamp(position.z, -limits.y, limits.y);
                transform.position = GS.U(position);
                Speed = 0f;
                _velocity.x = 0f;
                _velocity.z = 0f;
            }
            if (position.y < -10f)
            {
                ResetAt(_spawn, Mathf.PI);
            }
            Animate(delta);
        }

        void UpdateFlightVelocity(float delta)
        {
            float lift = 0f;
            if (ControlsEnabled)
            {
                lift = (Keys.Jump() ? 1f : 0f) - (Keys.Descend() ? 1f : 0f);
            }
            if (lift > 0f)
            {
                _flightLifted = true;
            }
            else if (_grounded)
            {
                _flightLifted = false;
            }
            if (lift == 0f && !_flightLifted && !_grounded)
            {
                _velocity.y -= Gravity * delta;
            }
            else
            {
                _velocity.y = lift > 0f ? lift * Definition.AscendRate : lift * Definition.DescendRate;
            }
            if (_grounded && _velocity.y <= 0f)
            {
                _velocity.y = -0.1f;
            }
            float ceiling = Mathf.Min(60f, Definition.MaxAltitude);
            _velocity.y = Mathf.Min(_velocity.y, Mathf.Max(0f, ceiling - GamePosition.y) / delta);
        }

        Vector2 HorizontalLimits()
        {
            if (!IsAirplane)
            {
                return new Vector2(WorldBound, WorldBound);
            }
            float halfWidth = Definition.CollisionWidth * 0.5f;
            float halfLength = Definition.CollisionLength * 0.5f;
            float c = Mathf.Abs(Mathf.Cos(_yaw));
            float s = Mathf.Abs(Mathf.Sin(_yaw));
            return new Vector2(Mathf.Min(WorldBound, CityLayout.HALF_SIZE - halfWidth * c - halfLength * s), Mathf.Min(WorldBound, CityLayout.HALF_SIZE - halfWidth * s - halfLength * c));
        }

        Vector3 HalfExtents()
        {
            Vector3 size = Definition.CollisionSize;
            return new Vector3(Mathf.Max(0.05f, size.x * 0.5f - Skin), Mathf.Max(0.05f, size.y * 0.5f - Skin), Mathf.Max(0.05f, size.z * 0.5f - Skin));
        }

        Vector3 Center(Vector3 unityPosition)
        {
            return unityPosition + Vector3.up * (Definition.CollisionHeight * 0.5f);
        }

        bool RotationIsFree(float yaw)
        {
            if (Mathf.Approximately(yaw, _yaw))
            {
                return true;
            }
            // Земля — отдельный слой, поэтому её не нужно исключать, как в Godot.
            return !Physics.CheckBox(Center(transform.position) + Vector3.up * 0.02f, HalfExtents(), GS.Yaw(yaw), Layers.WorldMask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>Аналог move_and_slide: до четырёх итераций скольжения вдоль препятствий. Возвращает сильнейший удар.</summary>
        float MoveAndSlide(float delta, Vector3 incoming, Vector3 incomingHorizontal)
        {
            Depenetrate();
            _onWall = false;
            bool hitFloor = false;
            float strongest = 0f;
            Vector3 remaining = GS.U(_velocity * delta);
            Vector3 unityVelocity = GS.U(_velocity);
            Quaternion rotation = transform.rotation;
            Vector3 half = HalfExtents();
            for (int iteration = 0; iteration < 4 && remaining.sqrMagnitude > 1e-8f; iteration++)
            {
                float distance = remaining.magnitude;
                Vector3 direction = remaining / distance;
                RaycastHit hit;
                if (!Physics.BoxCast(Center(transform.position), half, direction, out hit, rotation, distance + Skin, Layers.SolidMask, QueryTriggerInteraction.Ignore))
                {
                    transform.position += remaining;
                    break;
                }
                float travel = Mathf.Max(0f, hit.distance - Skin);
                transform.position += direction * travel;
                Vector3 normal = hit.normal;
                Vector3 gameNormal = GS.G(normal);
                if (normal.y > 0.66f)
                {
                    hitFloor = true;
                }
                else if (Mathf.Abs(normal.y) < 0.6f)
                {
                    _onWall = true;
                }
                if (IsAirplane)
                {
                    strongest = Mathf.Max(strongest, -Vector3.Dot(incoming, gameNormal));
                }
                else if (Mathf.Abs(gameNormal.y) < 0.6f)
                {
                    strongest = Mathf.Max(strongest, -Vector3.Dot(incomingHorizontal, gameNormal));
                }
                remaining = direction * (distance - travel);
                remaining -= normal * Vector3.Dot(remaining, normal);
                unityVelocity -= normal * Mathf.Min(0f, Vector3.Dot(unityVelocity, normal));
            }
            _velocity = GS.G(unityVelocity);
            // Пол под коробкой: короткий луч-коробка вниз (floor_snap_length 0.35).
            RaycastHit floor;
            bool wasGrounded = _grounded;
            _grounded = hitFloor;
            if (_velocity.y <= 0.01f && Physics.BoxCast(Center(transform.position), half, Vector3.down, out floor, rotation, (wasGrounded ? 0.35f : 0.06f) + Skin, Layers.SolidMask, QueryTriggerInteraction.Ignore) && floor.normal.y > 0.66f)
            {
                transform.position += Vector3.down * Mathf.Max(0f, floor.distance - Skin);
                _grounded = true;
                if (_velocity.y < 0f)
                {
                    _velocity.y = 0f;
                }
            }
            return strongest;
        }

        void Depenetrate()
        {
            Collider[] overlaps = Physics.OverlapBox(Center(transform.position), HalfExtents(), transform.rotation, Layers.SolidMask, QueryTriggerInteraction.Ignore);
            foreach (Collider other in overlaps)
            {
                Vector3 direction;
                float distance;
                if (Physics.ComputePenetration(_box, transform.position, transform.rotation, other, other.transform.position, other.transform.rotation, out direction, out distance))
                {
                    transform.position += direction * (distance + 0.001f);
                }
            }
        }

        // --- Анимация ------------------------------------------------------------------------

        void Animate(float delta)
        {
            float spin = _wheelRadius > 0f ? Speed * delta / _wheelRadius : 0f;
            for (int index = 0; index < _wheels.Count; index++)
            {
                _wheelSpin[index] = Mathf.Repeat(_wheelSpin[index] + spin, GS.TAU);
                ModelKit.SetEuler(_wheels[index], new Vector3(_wheelSpin[index], 0f, 0f));
            }
            for (int index = 0; index < _frontPivots.Count; index++)
            {
                _frontPivotYaw[index] = GS.LerpAngle(_frontPivotYaw[index], -_steering * 0.35f, 1f - Mathf.Exp(-12f * delta));
                ModelKit.SetEuler(_frontPivots[index], new Vector3(0f, _frontPivotYaw[index], 0f));
            }
            bool braking = Mathf.Abs(Speed) < Mathf.Abs(_lastVisualSpeed) - 0.01f;
            if (ControlsEnabled && Occupied)
            {
                braking = braking || (Speed > 0.1f && Keys.Back()) || (Id == "car" && Keys.Jump());
            }
            for (int index = 0; index < _brakeLights.Count; index++)
            {
                Mats.SetEmission(_brakeLights[index], _brakeColors[index], braking ? 2.2f : 0.45f);
            }
            _lastVisualSpeed = Speed;
            if (IsAirplane)
            {
                AnimateAirplane(delta);
                return;
            }
            if (Id != "bicycle" || _crank == null)
            {
                return;
            }
            if (Occupied && Mathf.Abs(Speed) > 0.1f)
            {
                _pedalPhase += Mathf.Abs(Speed) * delta * 1.7f;
            }
            ModelKit.SetEuler(_crank, new Vector3(_pedalPhase, 0f, 0f));
            Vector3 crank = ModelKit.GetPosition(_crank);
            for (int index = 0; index < _upperLegs.Count; index++)
            {
                float side = index == 0 ? -1f : 1f;
                Vector3 hip = new Vector3(side * 0.14f, 1.17f, 0.27f);
                Vector3 pedal = crank + Quaternion.AngleAxis(_pedalPhase * Mathf.Rad2Deg, Vector3.right) * new Vector3(side * 0.23f, 0f, side * 0.18f);
                Vector3 ankle = pedal + new Vector3(0f, 0.075f, -0.015f);
                Vector3 knee = new Vector3(side * 0.18f, 0.88f + (ankle.y - 0.43f) * 0.3f, -0.12f);
                ModelKit.PlaceTube(_upperLegs[index], hip, knee);
                ModelKit.PlaceTube(_lowerLegs[index], knee, ankle);
                ModelKit.SetPosition(_feet[index], ankle + new Vector3(0f, -0.015f, -0.045f));
            }
        }

        void AnimateAirplane(float delta)
        {
            bool airborne = Occupied && !Grounded;
            float pitch = airborne ? Mathf.Clamp(_velocity.y / Definition.AscendRate, -1f, 1f) * 0.12f : 0f;
            float bank = airborne ? -_steering * 0.23f : 0f;
            _visualPitch = GS.LerpAngle(_visualPitch, pitch, 1f - Mathf.Exp(-5f * delta));
            _visualBank = GS.LerpAngle(_visualBank, bank, 1f - Mathf.Exp(-5f * delta));
            ModelKit.SetEuler(_visual, new Vector3(_visualPitch, 0f, _visualBank));
            if (_propeller != null)
            {
                float target = Occupied ? 32f + Mathf.Abs(Speed) * 1.3f : 0f;
                _propellerSpeed = GS.MoveToward(_propellerSpeed, target, 70f * delta);
                _propellerAngle = Mathf.Repeat(_propellerAngle + _propellerSpeed * delta, GS.TAU);
                ModelKit.SetEuler(_propeller, new Vector3(0f, 0f, _propellerAngle));
            }
            if (_damageSmoke != null && _damageSmoke.gameObject.activeSelf)
            {
                _damageSmokePhase = Mathf.Repeat(_damageSmokePhase + delta * 0.8f, 1f);
                for (int index = 0; index < _damageSmokePuffs.Count; index++)
                {
                    float phase = Mathf.Repeat(_damageSmokePhase + index / 3f, 1f);
                    Transform puff = _damageSmokePuffs[index];
                    ModelKit.SetPosition(puff, new Vector3(Mathf.Sin(phase * GS.TAU + index) * 0.22f, 1.45f + phase * 1.2f, -1.6f + phase * 1.7f));
                    puff.localScale = Vector3.one * 0.34f * (0.35f + Mathf.Sin(phase * Mathf.PI) * 1.5f);
                }
            }
        }

        // --- Модели ----------------------------------------------------------------------------

        static Material M(string html, float metallic = 0f, float roughness = 0.85f)
        {
            return ModelKit.Paint(GS.Hex(html), metallic, roughness);
        }

        void RegisterPaint(Material body, Material trim)
        {
            body.SetFloat("_Glossiness", 1f - 0.34f);
            body.SetFloat("_Metallic", 0.12f);
            trim.SetFloat("_Glossiness", 0.5f);
            _paint = new[] { body, trim };
            _factoryPaint = new[] { body.color, trim.color };
            _paintKey = "";
        }

        Material BrakeLamp(string html)
        {
            Material lamp = ModelKit.Lamp(GS.Hex(html));
            _brakeLights.Add(lamp);
            _brakeColors.Add(GS.Hex(html));
            return lamp;
        }

        void AddWheel(Transform wheel)
        {
            _wheels.Add(wheel);
            _wheelSpin.Add(0f);
        }

        void AddPivot(Transform pivot)
        {
            _frontPivots.Add(pivot);
            _frontPivotYaw.Add(0f);
        }

        static Transform Rot(Transform node, float x, float y, float z)
        {
            ModelKit.SetEuler(node, new Vector3(x, y, z));
            return node;
        }

        void BuildScooter()
        {
            _visual = ModelKit.Node(transform, "ScooterVisual", Vector3.zero);
            Transform v = _visual;
            _wheelRadius = 0.34f;
            Material paint = M("ee806a");
            Material paintDark = M("bb5149");
            RegisterPaint(paint, paintDark);
            Material cream = M("fff1d6");
            Material dark = M("273341");
            Material metal = M("b6c6d0", 0.45f, 0.4f);
            Material tire = M("202630");
            ModelKit.Box(v, "Footboard", new Vector3(0.74f, 0.1f, 1.29f), new Vector3(0f, 0.46f, -0.08f), dark, 0.04f);
            for (int stripe = 0; stripe < 5; stripe++)
            {
                ModelKit.Box(v, "FootboardGrip", new Vector3(0.55f, 0.014f, 0.018f), new Vector3(0f, 0.518f, -0.44f + stripe * 0.16f), metal, 0.005f);
            }
            ModelKit.Box(v, "RearEngineBody", new Vector3(0.78f, 0.51f, 0.99f), new Vector3(0f, 0.71f, 0.6f), paint, 0.13f);
            ModelKit.Box(v, "EngineInset", new Vector3(0.81f, 0.24f, 0.62f), new Vector3(0f, 0.67f, 0.63f), paintDark, 0.05f);
            foreach (float side in new[] { -1f, 1f })
            {
                for (int vent = 0; vent < 4; vent++)
                {
                    ModelKit.Box(v, "EngineVent", new Vector3(0.023f, 0.017f, 0.16f), new Vector3(side * 0.418f, 0.67f + vent * 0.044f, 0.69f), dark, 0.006f);
                }
            }
            ModelKit.Box(v, "Seat", new Vector3(0.63f, 0.16f, 0.81f), new Vector3(0f, 1.015f, 0.35f), dark, 0.07f);
            ModelKit.Box(v, "SeatPiping", new Vector3(0.63f, 0.033f, 0.77f), new Vector3(0f, 1.024f, 0.35f), cream, 0.016f);
            ModelKit.Box(v, "SeatTop", new Vector3(0.59f, 0.07f, 0.73f), new Vector3(0f, 1.081f, 0.35f), dark, 0.033f);
            ModelKit.Box(v, "FrontLegShield", new Vector3(0.8f, 0.77f, 0.21f), new Vector3(0f, 0.9f, -0.6f), paint, 0.095f);
            ModelKit.Box(v, "LegShieldInset", new Vector3(0.61f, 0.6f, 0.024f), new Vector3(0f, 0.87f, -0.718f), cream, 0.06f);
            ModelKit.Box(v, "ShieldBadge", new Vector3(0.09f, 0.15f, 0.018f), new Vector3(0f, 1.04f, -0.741f), metal, 0.014f);
            ModelKit.Box(v, "FrontMudguard", new Vector3(0.36f, 0.13f, 0.56f), new Vector3(0f, 0.72f, -0.88f), paint, 0.06f);
            ModelKit.Box(v, "RearMudguard", new Vector3(0.37f, 0.18f, 0.63f), new Vector3(0f, 0.64f, 0.83f), paintDark, 0.07f);
            Rot(ModelKit.Cylinder(v, "Exhaust", 0.073f, 0.6f, new Vector3(0.36f, 0.38f, 0.69f), metal), Mathf.PI / 2f, 0f, 0f);
            Rot(ModelKit.Cylinder(v, "ExhaustTip", 0.048f, 0.018f, new Vector3(0.36f, 0.38f, 0.998f), dark), Mathf.PI / 2f, 0f, 0f);
            ModelKit.Tube(v, "Kickstand", new Vector3(-0.23f, 0.44f, 0.31f), new Vector3(-0.41f, 0.035f, 0.41f), 0.026f, dark);
            Transform rear = MotorWheel(v, "RearWheel", new Vector3(0f, 0.34f, 0.81f), 0.34f, 0.17f, tire, metal);
            Transform front = ModelKit.Node(v, "SteeringAssembly", new Vector3(0f, 0f, -0.9f));
            Transform frontWheel = MotorWheel(front, "FrontWheel", new Vector3(0f, 0.34f, 0f), 0.34f, 0.17f, tire, metal);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(front, "FrontFork", new Vector3(side * 0.13f, 0.34f, 0f), new Vector3(side * 0.13f, 1.12f, 0.08f), 0.034f, metal);
                ModelKit.Tube(front, "Handlebar", new Vector3(0f, 1.33f, 0.06f), new Vector3(side * 0.36f, 1.33f, 0.17f), 0.032f, metal);
                ModelKit.Box(front, "HandlebarGrip", new Vector3(0.16f, 0.068f, 0.07f), new Vector3(side * 0.34f, 1.33f, 0.17f), dark, 0.025f);
                ModelKit.Tube(front, "BrakeLever", new Vector3(side * 0.25f, 1.3f, 0.14f), new Vector3(side * 0.38f, 1.3f, 0.1f), 0.012f, metal);
                ModelKit.Tube(front, "MirrorStem", new Vector3(side * 0.24f, 1.35f, 0.11f), new Vector3(side * 0.38f, 1.65f, 0.02f), 0.017f, metal);
                ModelKit.Box(front, "MirrorHousing", new Vector3(0.18f, 0.12f, 0.05f), new Vector3(side * 0.39f, 1.68f, 0.02f), paintDark, 0.043f);
                ModelKit.Box(front, "MirrorGlass", new Vector3(0.15f, 0.085f, 0.018f), new Vector3(side * 0.39f, 1.68f, 0.053f), metal, 0.025f);
            }
            ModelKit.Box(front, "HeadlightHousing", new Vector3(0.41f, 0.26f, 0.27f), new Vector3(0f, 1.27f, 0.03f), paint, 0.065f);
            ModelKit.Box(front, "Headlight", new Vector3(0.29f, 0.16f, 0.03f), new Vector3(0f, 1.27f, -0.12f), ModelKit.Lamp(GS.Hex("fff2c9")), 0.035f);
            ModelKit.Box(front, "Dashboard", new Vector3(0.21f, 0.11f, 0.028f), new Vector3(0f, 1.36f, 0.175f), dark, 0.02f);
            ModelKit.Box(front, "Speedometer", new Vector3(0.13f, 0.06f, 0.014f), new Vector3(0f, 1.37f, 0.194f), cream, 0.015f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(v, "FrontIndicator", new Vector3(0.085f, 0.09f, 0.045f), new Vector3(side * 0.32f, 1.05f, -0.749f), ModelKit.Lamp(GS.Hex("f9bf54")), 0.02f);
            }
            ModelKit.Box(v, "TailLamp", new Vector3(0.3f, 0.12f, 0.036f), new Vector3(0f, 0.85f, 1.114f), BrakeLamp("f86255"), 0.025f);
            ModelKit.Box(v, "NumberPlate", new Vector3(0.24f, 0.11f, 0.023f), new Vector3(0f, 0.63f, 1.115f), cream, 0.01f);
            ModelKit.Box(v, "RearRack", new Vector3(0.52f, 0.06f, 0.48f), new Vector3(0f, 1.04f, 0.9f), metal, 0.02f);
            MakeParcel(new Vector3(0f, 1.26f, 0.89f), new Vector3(0.48f, 0.38f, 0.42f));
            AddWheel(frontWheel);
            AddWheel(rear);
            AddPivot(front);
            BuildRider();
            ModelKit.SetPosition(_rider, new Vector3(0f, -0.09f, 0f));
            for (int index = 0; index < _upperLegs.Count; index++)
            {
                float side = index == 0 ? -1f : 1f;
                ModelKit.PlaceTube(_upperLegs[index], new Vector3(side * 0.14f, 1.17f, 0.27f), new Vector3(side * 0.27f, 0.83f, -0.15f));
                ModelKit.PlaceTube(_lowerLegs[index], new Vector3(side * 0.27f, 0.83f, -0.15f), new Vector3(side * 0.27f, 0.61f, -0.14f));
                ModelKit.SetPosition(_feet[index], new Vector3(side * 0.27f, 0.61f, -0.24f));
            }
        }

        void BuildCar()
        {
            _visual = ModelKit.Node(transform, "CarVisual", Vector3.zero);
            Transform v = _visual;
            _wheelRadius = 0.36f;
            Material paint = M("56aabb");
            Material paintDark = M("2b7b91");
            RegisterPaint(paint, paintDark);
            Material cream = M("fbf1d7");
            Material dark = M("283541");
            Material rubber = M("1e2631");
            Material metal = M("b7c6cf", 0.55f, 0.36f);
            Material glass = M("2a4658", 0.55f, 0.06f);
            ModelKit.Box(v, "Body", new Vector3(1.77f, 0.59f, 3.8f), new Vector3(0f, 0.59f, 0f), paint, 0.2f);
            ModelKit.Box(v, "Sill", new Vector3(1.82f, 0.13f, 2.46f), new Vector3(0f, 0.36f, 0.12f), paintDark, 0.045f);
            ModelKit.Box(v, "Bonnet", new Vector3(1.67f, 0.16f, 1.16f), new Vector3(0f, 0.89f, -1.29f), paint, 0.07f);
            ModelKit.Box(v, "BonnetCenterLine", new Vector3(0.019f, 0.013f, 0.85f), new Vector3(0f, 0.979f, -1.31f), paintDark, 0.005f);
            ModelKit.Box(v, "RearHatch", new Vector3(1.62f, 0.19f, 0.82f), new Vector3(0f, 0.88f, 1.48f), paint, 0.075f);
            ModelKit.Box(v, "Cabin", new Vector3(1.65f, 0.66f, 1.88f), new Vector3(0f, 1.14f, 0.12f), paint, 0.15f);
            ModelKit.Box(v, "Roof", new Vector3(1.55f, 0.11f, 1.68f), new Vector3(0f, 1.488f, 0.16f), cream, 0.055f);
            Rot(ModelKit.Box(v, "Windshield", new Vector3(1.4f, 0.48f, 0.038f), new Vector3(0f, 1.18f, -0.844f), glass, 0.045f), -0.18f, 0f, 0f);
            ModelKit.Box(v, "WindshieldTopTrim", new Vector3(1.39f, 0.034f, 0.05f), new Vector3(0f, 1.419f, -0.798f), cream, 0.012f);
            ModelKit.Box(v, "RearWindow", new Vector3(1.36f, 0.4f, 0.035f), new Vector3(0f, 1.18f, 1.081f), glass, 0.04f);
            ModelKit.Tube(v, "RearWiper", new Vector3(-0.39f, 1.03f, 1.113f), new Vector3(0.21f, 1.18f, 1.113f), 0.012f, dark);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(v, "FrontSideWindow", new Vector3(0.028f, 0.44f, 0.75f), new Vector3(side * 0.833f, 1.18f, -0.345f), glass, 0.03f);
                ModelKit.Box(v, "RearSideWindow", new Vector3(0.028f, 0.44f, 0.7f), new Vector3(side * 0.833f, 1.18f, 0.495f), glass, 0.03f);
                ModelKit.Box(v, "WindowPillar", new Vector3(0.05f, 0.58f, 0.092f), new Vector3(side * 0.85f, 1.14f, 0.078f), dark, 0.012f);
                ModelKit.Box(v, "WindowSillTrim", new Vector3(0.052f, 0.03f, 1.66f), new Vector3(side * 0.859f, 0.947f, 0.05f), metal, 0.011f);
                foreach (float z in new[] { -0.43f, 0.49f })
                {
                    ModelKit.Box(v, "DoorInset", new Vector3(0.023f, 0.33f, 0.81f), new Vector3(side * 0.893f, 0.745f, z), paintDark, 0.025f);
                    ModelKit.Box(v, "DoorPanel", new Vector3(0.034f, 0.29f, 0.765f), new Vector3(side * 0.91f, 0.753f, z), paint, 0.025f);
                    ModelKit.Box(v, "DoorHandle", new Vector3(0.041f, 0.042f, 0.17f), new Vector3(side * 0.94f, 0.87f, z + 0.23f), metal, 0.014f);
                }
                ModelKit.Box(v, "DoorDeliveryBadge", new Vector3(0.038f, 0.17f, 0.28f), new Vector3(side * 0.944f, 0.74f, -0.43f), cream, 0.025f);
                ModelKit.Box(v, "DeliveryBadgeStripe", new Vector3(0.047f, 0.034f, 0.18f), new Vector3(side * 0.95f, 0.745f, -0.43f), paintDark, 0.009f);
                ModelKit.Tube(v, "MirrorStem", new Vector3(side * 0.84f, 1.01f, -0.68f), new Vector3(side * 0.97f, 1.06f, -0.73f), 0.026f, dark);
                ModelKit.Box(v, "MirrorHousing", new Vector3(0.17f, 0.13f, 0.23f), new Vector3(side * 1.005f, 1.09f, -0.74f), paint, 0.045f);
                ModelKit.Box(v, "MirrorGlass", new Vector3(0.135f, 0.09f, 0.021f), new Vector3(side * 1.005f, 1.1f, -0.613f), metal, 0.023f);
                ModelKit.Box(v, "FrontLamp", new Vector3(0.48f, 0.21f, 0.056f), new Vector3(side * 0.56f, 0.75f, -1.91f), ModelKit.Lamp(GS.Hex("fff0ca")), 0.045f);
                ModelKit.Box(v, "FrontIndicator", new Vector3(0.11f, 0.11f, 0.047f), new Vector3(side * 0.79f, 0.7f, -1.931f), ModelKit.Lamp(GS.Hex("f7b94d")), 0.02f);
                ModelKit.Box(v, "RearLamp", new Vector3(0.37f, 0.24f, 0.055f), new Vector3(side * 0.62f, 0.72f, 1.91f), BrakeLamp("ec6558"), 0.045f);
                ModelKit.Box(v, "RearReverseLamp", new Vector3(0.14f, 0.065f, 0.062f), new Vector3(side * 0.59f, 0.66f, 1.913f), cream, 0.016f);
                foreach (float z in new[] { -1.2f, 1.23f })
                {
                    ModelKit.Box(v, "WheelArchTrim", new Vector3(0.1f, 0.25f, 0.83f), new Vector3(side * 0.882f, 0.62f, z), paintDark, 0.075f);
                    ModelKit.Ellipsoid(v, "FenderFlare", new Vector3(0.2f, 0.24f, 1f), new Vector3(side * 0.85f, 0.86f, z), paint);
                    Transform parent = v;
                    Vector3 position = new Vector3(side * 0.86f, 0.36f, z);
                    if (z < 0f)
                    {
                        Transform pivot = ModelKit.Node(v, "FrontWheelSteering", position);
                        AddPivot(pivot);
                        parent = pivot;
                        position = Vector3.zero;
                    }
                    AddWheel(MotorWheel(parent, "CarWheel", position, 0.36f, 0.24f, rubber, metal));
                }
            }
            ModelKit.Box(v, "FrontBumper", new Vector3(1.78f, 0.17f, 0.16f), new Vector3(0f, 0.43f, -1.925f), cream, 0.065f);
            ModelKit.Box(v, "RearBumper", new Vector3(1.78f, 0.17f, 0.16f), new Vector3(0f, 0.43f, 1.925f), cream, 0.065f);
            ModelKit.Box(v, "FrontGrille", new Vector3(0.64f, 0.25f, 0.035f), new Vector3(0f, 0.71f, -1.927f), dark, 0.04f);
            for (int line = 0; line < 4; line++)
            {
                ModelKit.Box(v, "GrilleSlat", new Vector3(0.53f, 0.016f, 0.018f), new Vector3(0f, 0.625f + line * 0.055f, -1.952f), metal, 0.005f);
            }
            ModelKit.Box(v, "GrilleBadge", new Vector3(0.082f, 0.072f, 0.023f), new Vector3(0f, 0.76f, -1.976f), cream, 0.018f);
            foreach (float z in new[] { -2.012f, 2.012f })
            {
                ModelKit.Box(v, "NumberPlate", new Vector3(0.44f, 0.12f, 0.022f), new Vector3(0f, 0.43f, z), cream, 0.01f);
                for (int stripe = 0; stripe < 7; stripe++)
                {
                    ModelKit.Box(v, "PlateLetter", new Vector3(0.026f, 0.055f, 0.008f), new Vector3(-0.15f + stripe * 0.046f, 0.43f, z + Mathf.Sign(z) * 0.016f), dark, 0.004f);
                }
            }
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(v, "WindshieldWiper", new Vector3(side * 0.44f, 1f, -0.91f), new Vector3(side * 0.13f, 1.145f, -0.875f), 0.01f, dark);
                ModelKit.Box(v, "RoofRackRail", new Vector3(0.055f, 0.045f, 1.19f), new Vector3(side * 0.5f, 1.576f, 0.21f), metal, 0.018f);
            }
            foreach (float z in new[] { -0.32f, 0.7f })
            {
                ModelKit.Box(v, "RoofRackCrossbar", new Vector3(1.07f, 0.045f, 0.055f), new Vector3(0f, 1.61f, z), dark, 0.018f);
            }
            MakeParcel(new Vector3(0f, 1.84f, 0.43f), new Vector3(0.69f, 0.43f, 0.58f));
        }

        void BuildAirplane()
        {
            _visual = ModelKit.Node(transform, "AirCourierVisual", Vector3.zero);
            Transform v = _visual;
            _wheelRadius = 0.27f;
            Material paint = M("ecb248");
            Material trim = M("c77735");
            RegisterPaint(paint, trim);
            Material cream = M("fff2d5");
            Material dark = M("263747");
            Material rubber = M("202b36");
            Material metal = M("c1ced2", 0.45f, 0.35f);
            Material glass = Mats.Unlit(new Color(0.40f, 0.71f, 0.80f, 0.62f), true, true);
            ModelKit.Ellipsoid(v, "RoundedFuselage", new Vector3(1.17f, 1.19f, 3.85f), new Vector3(0f, 1.04f, -0.34f), paint);
            ModelKit.Ellipsoid(v, "TaperedTailBoom", new Vector3(0.57f, 0.62f, 2.45f), new Vector3(0f, 1.08f, 1.18f), paint);
            ModelKit.Ellipsoid(v, "EngineCowling", new Vector3(1.04f, 1.03f, 0.83f), new Vector3(0f, 1.08f, -1.85f), trim);
            Rot(ModelKit.Cylinder(v, "EngineRing", 0.44f, 0.12f, new Vector3(0f, 1.08f, -2.20f), metal, 24), Mathf.PI / 2f, 0f, 0f);
            foreach (float side in new[] { -1f, 1f })
            {
                for (int vent = 0; vent < 4; vent++)
                {
                    ModelKit.Box(v, "EngineCoolingVent", new Vector3(0.025f, 0.16f, 0.055f), new Vector3(side * 0.505f, 1.08f, -1.97f + vent * 0.15f), dark, 0.012f);
                }
                ModelKit.Tube(v, "FuselagePinstripe", new Vector3(side * 0.56f, 1.10f, -1.3f), new Vector3(side * 0.29f, 1.15f, 1.43f), 0.026f, cream, 8);
                ModelKit.Box(v, "AirMailBadge", new Vector3(0.022f, 0.24f, 0.37f), new Vector3(side * 0.588f, 1.18f, 0.59f), cream, 0.045f);
                ModelKit.Box(v, "AirMailBadgeStripe", new Vector3(0.03f, 0.045f, 0.22f), new Vector3(side * 0.604f, 1.18f, 0.59f), trim, 0.012f);
            }
            ModelKit.Box(v, "RoundedMainWing", new Vector3(5.8f, 0.20f, 1.35f), new Vector3(0f, 0.99f, -0.34f), paint, 0.09f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(v, "WingTipPaint", new Vector3(0.30f, 0.205f, 1.28f), new Vector3(side * 2.72f, 1f, -0.34f), trim, 0.09f);
                ModelKit.Box(v, "WingStripe", new Vector3(0.18f, 0.014f, 1.14f), new Vector3(side * 2.39f, 1.10f, -0.34f), cream, 0.006f);
                ModelKit.Box(v, "AileronSeam", new Vector3(1.79f, 0.014f, 0.018f), new Vector3(side * 1.73f, 1.10f, 0.12f), trim, 0.005f);
                for (int rib = 0; rib < 3; rib++)
                {
                    ModelKit.Box(v, "WingRib", new Vector3(0.018f, 0.014f, 0.99f), new Vector3(side * (0.93f + rib * 0.53f), 1.10f, -0.37f), cream, 0.005f);
                }
                ModelKit.Tube(v, "WingSupport", new Vector3(side * 0.39f, 0.61f, -0.39f), new Vector3(side * 1.92f, 0.90f, -0.39f), 0.036f, metal);
                ModelKit.Ellipsoid(v, "WingNavigationLamp", new Vector3(0.12f, 0.12f, 0.18f), new Vector3(side * 2.87f, 1.03f, -0.61f), ModelKit.Lamp(side < 0f ? GS.Hex("ee7165") : GS.Hex("76cea0")));
                Rot(ModelKit.Cylinder(v, side < 0f ? "WingGunBarrelLeft" : "WingGunBarrelRight", 0.055f, 0.77f, new Vector3(side * 1.18f, 0.88f, -1.02f), dark, 12), Mathf.PI / 2f, 0f, 0f);
                Rot(ModelKit.Cylinder(v, "WingGunMuzzle", 0.075f, 0.11f, new Vector3(side * 1.18f, 0.88f, -1.44f), metal, 12), Mathf.PI / 2f, 0f, 0f);
                ModelKit.Box(v, "WingGunFairing", new Vector3(0.21f, 0.18f, 0.56f), new Vector3(side * 1.18f, 0.89f, -0.55f), trim, 0.07f);
            }
            ModelKit.Box(v, "Tailplane", new Vector3(2.35f, 0.13f, 0.75f), new Vector3(0f, 1.24f, 1.95f), paint, 0.06f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(v, "TailplaneTip", new Vector3(0.22f, 0.14f, 0.69f), new Vector3(side * 1.05f, 1.245f, 1.95f), trim, 0.055f);
                ModelKit.Box(v, "ElevatorSeam", new Vector3(0.88f, 0.013f, 0.02f), new Vector3(side * 0.61f, 1.314f, 2.15f), cream, 0.005f);
            }
            Rot(ModelKit.Box(v, "RoundedTailFin", new Vector3(0.16f, 1.14f, 0.83f), new Vector3(0f, 1.66f, 1.94f), paint, 0.075f), -0.14f, 0f, 0f);
            ModelKit.Box(v, "Rudder", new Vector3(0.17f, 0.75f, 0.21f), new Vector3(0f, 1.69f, 2.23f), trim, 0.07f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(v, "FinInsignia", new Vector3(0.014f, 0.18f, 0.30f), new Vector3(side * 0.091f, 1.86f, 1.98f), cream, 0.035f);
            }
            ModelKit.Ellipsoid(v, "TailLamp", new Vector3(0.09f, 0.09f, 0.12f), new Vector3(0f, 1.30f, 2.40f), ModelKit.Lamp(GS.Hex("fff2d5")));
            ModelKit.Box(v, "CockpitWell", new Vector3(0.84f, 0.13f, 1.14f), new Vector3(0f, 1.51f, 0.13f), dark, 0.06f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(v, "CockpitRim", new Vector3(0.075f, 0.10f, 1.21f), new Vector3(side * 0.45f, 1.59f, 0.13f), cream, 0.035f);
            }
            ModelKit.Box(v, "CockpitRearRim", new Vector3(0.91f, 0.11f, 0.10f), new Vector3(0f, 1.59f, 0.69f), cream, 0.04f);
            ModelKit.Box(v, "PilotSeat", new Vector3(0.55f, 0.16f, 0.62f), new Vector3(0f, 1.38f, 0.39f), dark, 0.065f);
            ModelKit.Box(v, "PilotSeatBack", new Vector3(0.56f, 0.46f, 0.14f), new Vector3(0f, 1.61f, 0.65f), trim, 0.06f);
            Rot(ModelKit.Box(v, "CockpitWindscreen", new Vector3(0.96f, 0.40f, 0.04f), new Vector3(0f, 1.79f, -0.50f), glass, 0.018f), -0.23f, 0f, 0f);
            ModelKit.Tube(v, "WindscreenTopFrame", new Vector3(-0.48f, 1.98f, -0.55f), new Vector3(0.48f, 1.98f, -0.55f), 0.022f, cream);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(v, "WindscreenSideFrame", new Vector3(side * 0.47f, 1.59f, -0.46f), new Vector3(side * 0.47f, 1.98f, -0.55f), 0.022f, cream);
            }
            ModelKit.Box(v, "InstrumentPanel", new Vector3(0.71f, 0.22f, 0.10f), new Vector3(0f, 1.58f, -0.37f), dark, 0.04f);
            foreach (float side in new[] { -1f, 0f, 1f })
            {
                Rot(ModelKit.Cylinder(v, "FlightInstrument", 0.065f, 0.015f, new Vector3(side * 0.19f, 1.61f, -0.31f), cream), Mathf.PI / 2f, 0f, 0f);
                ModelKit.Box(v, "InstrumentNeedle", new Vector3(0.013f, 0.058f, 0.012f), new Vector3(side * 0.19f, 1.62f, -0.297f), trim, 0.004f);
            }
            ModelKit.Tube(v, "ControlColumn", new Vector3(0f, 1.33f, -0.18f), new Vector3(0f, 1.64f, -0.48f), 0.033f, metal);
            ModelKit.Tube(v, "PilotYoke", new Vector3(-0.38f, 1.64f, -0.48f), new Vector3(0.38f, 1.64f, -0.48f), 0.039f, dark);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(v, "MainLandingStrut", new Vector3(side * 0.35f, 0.72f, -0.39f), new Vector3(side * 0.88f, 0.27f, -0.48f), 0.045f, metal);
                ModelKit.Box(v, "LandingStrutFairing", new Vector3(0.20f, 0.37f, 0.21f), new Vector3(side * 0.75f, 0.48f, -0.46f), trim, 0.075f);
                AddWheel(MotorWheel(v, "MainLandingWheel", new Vector3(side * 0.88f, 0.27f, -0.48f), 0.27f, 0.17f, rubber, metal));
            }
            ModelKit.Tube(v, "NoseLandingStrut", new Vector3(0f, 0.64f, -1.56f), new Vector3(0f, 0.22f, -1.67f), 0.039f, metal);
            Transform nose = ModelKit.Node(v, "NoseWheelSteering", new Vector3(0f, 0.22f, -1.67f));
            AddWheel(MotorWheel(nose, "NoseWheel", Vector3.zero, 0.22f, 0.14f, rubber, metal));
            AddPivot(nose);
            ModelKit.Ellipsoid(v, "LandingLight", new Vector3(0.23f, 0.19f, 0.055f), new Vector3(0f, 0.84f, -2.20f), ModelKit.Lamp(GS.Hex("fff3d2")));
            _propeller = ModelKit.Node(v, "SpinningPropeller", new Vector3(0f, 1.08f, -2.36f));
            ModelKit.Box(_propeller, "PropellerBlade", new Vector3(0.15f, 1.76f, 0.07f), Vector3.zero, dark, 0.06f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(_propeller, "PropellerTip", new Vector3(0.153f, 0.22f, 0.074f), new Vector3(0f, side * 0.75f, 0f), cream, 0.055f);
            }
            ModelKit.Ellipsoid(_propeller, "PropellerSpinner", new Vector3(0.34f, 0.34f, 0.40f), new Vector3(0f, 0f, -0.085f), paint);
            ModelKit.Box(v, "RearCargoTray", new Vector3(0.73f, 0.07f, 0.62f), new Vector3(0f, 1.43f, 1.10f), metal, 0.025f);
            MakeParcel(new Vector3(0f, 1.65f, 1.10f), new Vector3(0.61f, 0.38f, 0.48f));
            BuildRider();
            ModelKit.SetPosition(_rider, new Vector3(0f, 0.25f, 0.25f));
            for (int index = 0; index < _upperLegs.Count; index++)
            {
                float side = index == 0 ? -1f : 1f;
                ModelKit.PlaceTube(_upperLegs[index], new Vector3(side * 0.14f, 1.17f, 0.27f), new Vector3(side * 0.22f, 0.98f, -0.10f));
                ModelKit.PlaceTube(_lowerLegs[index], new Vector3(side * 0.22f, 0.98f, -0.10f), new Vector3(side * 0.23f, 0.77f, -0.35f));
                ModelKit.SetPosition(_feet[index], new Vector3(side * 0.23f, 0.75f, -0.41f));
            }
            _damageSmoke = ModelKit.Node(v, "AircraftDamageSmoke", Vector3.zero);
            Material smoke = M("4b505b");
            for (int index = 0; index < 3; index++)
            {
                _damageSmokePuffs.Add(ModelKit.Ellipsoid(_damageSmoke, "DamageSmokePuff", new Vector3(0.34f, 0.34f, 0.34f), Vector3.zero, smoke));
            }
            SetCombatHealth(CombatHealth);
        }

        void BuildBicycle()
        {
            _visual = ModelKit.Node(transform, "BicycleVisual", Vector3.zero);
            Transform v = _visual;
            Material paint = M("efb64a");
            Material trim = M("d58030");
            RegisterPaint(paint, trim);
            Material saddleTrim = M("d58030");
            Material reflector = M("efb64a");
            Material dark = M("253746");
            Material tire = M("202936");
            Material metal = M("b9ced0", 0.25f, 0.65f);
            Material cream = M("f4eddc");
            Material red = M("ed6a65");
            Vector3 crank = new Vector3(0f, 0.43f, 0.04f);
            Vector3 seat = new Vector3(0f, 1.03f, 0.32f);
            Vector3 steering = new Vector3(0f, 1.1f, -0.55f);
            Vector3 axle = new Vector3(0f, 0.43f, 0.82f);
            ModelKit.Tube(v, "SeatTube", crank, seat, 0.045f, paint);
            ModelKit.Tube(v, "TopTube", seat, steering, 0.045f, paint);
            ModelKit.Tube(v, "DownTube", steering, crank, 0.047f, paint);
            ModelKit.Tube(v, "SeatPost", seat, new Vector3(0f, 1.16f, 0.36f), 0.031f, metal);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(v, "SeatStay", seat + new Vector3(side * 0.065f, 0f, 0f), axle + new Vector3(side * 0.14f, 0f, 0f), 0.022f, paint);
                ModelKit.Tube(v, "ChainStay", crank + new Vector3(side * 0.06f, 0f, 0f), axle + new Vector3(side * 0.14f, 0f, 0f), 0.025f, paint);
                ModelKit.Ellipsoid(v, "RearAxleBolt", new Vector3(0.065f, 0.065f, 0.065f), axle + new Vector3(side * 0.18f, 0f, 0f), metal);
            }
            foreach (Vector3 joint in new[] { crank, seat, steering })
            {
                ModelKit.Ellipsoid(v, "FrameJoint", new Vector3(0.11f, 0.11f, 0.11f), joint, paint);
            }
            Rot(ModelKit.Box(v, "FrameBadge", new Vector3(0.025f, 0.08f, 0.24f), new Vector3(0.051f, 0.79f, -0.24f), cream, 0.012f), -0.5f, 0f, 0f);
            ModelKit.Box(v, "FrameBadgeStripe", new Vector3(0.014f, 0.018f, 0.12f), new Vector3(0.069f, 0.79f, -0.24f), trim, 0.005f);
            ModelKit.Box(v, "Saddle", new Vector3(0.3f, 0.11f, 0.43f), new Vector3(0f, 1.2f, 0.3f), dark, 0.045f);
            ModelKit.Box(v, "SaddleInset", new Vector3(0.22f, 0.018f, 0.29f), new Vector3(0f, 1.256f, 0.33f), saddleTrim, 0.007f);
            ModelKit.Box(v, "RearRack", new Vector3(0.44f, 0.055f, 0.4f), new Vector3(0f, 0.98f, 0.9f), dark, 0.015f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(v, "RackSupport", axle + new Vector3(side * 0.17f, 0f, 0f), new Vector3(side * 0.18f, 0.98f, 0.9f), 0.018f, metal);
            }
            ModelKit.Box(v, "RearReflector", new Vector3(0.15f, 0.065f, 0.035f), new Vector3(0f, 0.98f, 1.116f), red, 0.012f);
            _parcel = ModelKit.Node(v, "RearRackParcel", new Vector3(0f, 1.165f, 0.9f));
            Material cardboard = M("ca9861");
            ModelKit.Box(_parcel, "Box", new Vector3(0.43f, 0.32f, 0.35f), Vector3.zero, cardboard, 0.025f);
            ModelKit.Box(_parcel, "TopTape", new Vector3(0.06f, 0.008f, 0.32f), new Vector3(0f, 0.164f, 0f), cream, 0.003f);
            ModelKit.Box(_parcel, "BackTape", new Vector3(0.06f, 0.29f, 0.008f), new Vector3(0f, 0f, 0.178f), cream, 0.003f);
            ModelKit.Box(_parcel, "ShippingLabel", new Vector3(0.14f, 0.1f, 0.012f), new Vector3(-0.11f, 0.026f, 0.181f), cream, 0.006f);
            for (int stripe = 0; stripe < 6; stripe++)
            {
                ModelKit.Box(_parcel, "LabelBarcode", new Vector3(0.006f, 0.036f, 0.009f), new Vector3(-0.157f + stripe * 0.016f, 0.02f, 0.191f), dark, 0.002f);
            }
            ModelKit.SetVisible(_parcel, IsCarrying);
            ModelKit.Tube(v, "Kickstand", new Vector3(-0.14f, 0.43f, 0.43f), new Vector3(-0.24f, 0.075f, 0.54f), 0.025f, dark);
            Transform rear = BicycleWheel(v, "RearWheel", axle, tire, metal);
            Transform front = ModelKit.Node(v, "SteeringAssembly", steering);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(front, "Fork", new Vector3(side * 0.13f, 0.04f, 0f), new Vector3(side * 0.13f, -0.67f, -0.27f), 0.026f, paint);
            }
            ModelKit.Tube(front, "HandlebarStem", Vector3.zero, new Vector3(0f, 0.26f, -0.08f), 0.033f, metal);
            ModelKit.Tube(front, "Handlebar", new Vector3(-0.37f, 0.27f, -0.08f), new Vector3(0.37f, 0.27f, -0.08f), 0.025f, metal);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(front, "HandlebarEnd", new Vector3(side * 0.37f, 0.27f, -0.08f), new Vector3(side * 0.37f, 0.29f, -0.22f), 0.024f, metal);
                ModelKit.Box(front, "HandlebarGrip", new Vector3(0.065f, 0.065f, 0.16f), new Vector3(side * 0.37f, 0.29f, -0.18f), dark, 0.023f);
                ModelKit.Tube(front, "BrakeLever", new Vector3(side * 0.3f, 0.26f, -0.1f), new Vector3(side * 0.3f, 0.26f, -0.2f), 0.012f, dark);
            }
            ModelKit.Box(front, "FrontLight", new Vector3(0.12f, 0.09f, 0.08f), new Vector3(0f, 0.24f, -0.15f), dark, 0.02f);
            ModelKit.Box(front, "LightLens", new Vector3(0.1f, 0.065f, 0.02f), new Vector3(0f, 0.24f, -0.2f), cream, 0.01f);
            ModelKit.Ellipsoid(front, "Bell", new Vector3(0.1f, 0.05f, 0.09f), new Vector3(-0.21f, 0.31f, -0.08f), metal);
            Transform frontWheel = BicycleWheel(front, "FrontWheel", new Vector3(0f, -0.67f, -0.27f), tire, metal);
            Rot(ModelKit.Cylinder(v, "Chainring", 0.13f, 0.035f, crank + new Vector3(0.14f, 0f, 0f), metal), 0f, 0f, Mathf.PI / 2f);
            for (int tooth = 0; tooth < 10; tooth++)
            {
                float angle = tooth * GS.TAU / 10f;
                ModelKit.Ellipsoid(v, "ChainringTooth", new Vector3(0.035f, 0.035f, 0.035f), crank + new Vector3(0.16f, Mathf.Cos(angle) * 0.13f, Mathf.Sin(angle) * 0.13f), dark);
            }
            ModelKit.Tube(v, "UpperChain", new Vector3(0.17f, 0.54f, 0.06f), new Vector3(0.17f, 0.505f, 0.82f), 0.012f, dark);
            ModelKit.Tube(v, "LowerChain", new Vector3(0.17f, 0.32f, 0.06f), new Vector3(0.17f, 0.355f, 0.82f), 0.012f, dark);
            _crank = ModelKit.Node(v, "PedalCrank", crank);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Tube(_crank, "CrankArm", new Vector3(side * 0.18f, 0f, 0f), new Vector3(side * 0.18f, 0f, side * 0.18f), 0.018f, metal);
                ModelKit.Box(_crank, "Pedal", new Vector3(0.15f, 0.04f, 0.11f), new Vector3(side * 0.23f, 0f, side * 0.18f), dark, 0.012f);
                ModelKit.Box(_crank, "PedalReflector", new Vector3(0.08f, 0.018f, 0.015f), new Vector3(side * 0.23f, 0f, side * 0.18f - 0.06f), reflector, 0.006f);
            }
            AddWheel(frontWheel);
            AddWheel(rear);
            AddPivot(front);
            BuildRider();
        }

        void MakeParcel(Vector3 origin, Vector3 dimensions)
        {
            _parcel = ModelKit.Node(_visual, "SecuredDeliveryParcel", origin);
            Material cardboard = M("c89459");
            Material cream = M("fff0d7");
            Material dark = M("29333f");
            ModelKit.Box(_parcel, "Parcel", dimensions, Vector3.zero, cardboard, 0.03f);
            ModelKit.Box(_parcel, "TopTape", new Vector3(0.07f, 0.011f, dimensions.z - 0.02f), new Vector3(0f, dimensions.y / 2f + 0.004f, 0f), cream, 0.004f);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Box(_parcel, "SecuringStrap", new Vector3(0.033f, dimensions.y + 0.026f, dimensions.z + 0.026f), new Vector3(side * dimensions.x * 0.33f, 0f, 0f), dark, 0.01f);
            }
            ModelKit.Box(_parcel, "ShippingLabel", new Vector3(0.18f, 0.12f, 0.014f), new Vector3(-dimensions.x * 0.22f, 0.035f, dimensions.z / 2f + 0.011f), cream, 0.01f);
            for (int stripe = 0; stripe < 7; stripe++)
            {
                ModelKit.Box(_parcel, "ParcelBarcode", new Vector3(0.007f, 0.052f, 0.008f), new Vector3(-dimensions.x * 0.22f - 0.065f + stripe * 0.019f, 0.025f, dimensions.z / 2f + 0.022f), dark, 0.002f);
            }
            ModelKit.SetVisible(_parcel, IsCarrying);
        }

        static Transform MotorWheel(Transform parent, string name, Vector3 center, float radius, float width, Material tire, Material rim)
        {
            Transform wheel = ModelKit.Node(parent, name, center);
            Rot(ModelKit.Cylinder(wheel, "Tire", radius, width, Vector3.zero, tire, 24), 0f, 0f, Mathf.PI / 2f);
            foreach (float side in new[] { -1f, 1f })
            {
                Rot(ModelKit.Cylinder(wheel, "Rim", radius * 0.67f, 0.014f, new Vector3(side * (width / 2f + 0.006f), 0f, 0f), rim, 20), 0f, 0f, Mathf.PI / 2f);
                Rot(ModelKit.Cylinder(wheel, "RimInset", radius * 0.53f, 0.019f, new Vector3(side * (width / 2f + 0.012f), 0f, 0f), tire, 20), 0f, 0f, Mathf.PI / 2f);
                for (int spoke = 0; spoke < 5; spoke++)
                {
                    float angle = spoke * GS.TAU / 5f;
                    float x = side * (width / 2f + 0.027f);
                    ModelKit.Tube(wheel, "RimSpoke", new Vector3(x, 0f, 0f), new Vector3(x, Mathf.Cos(angle) * radius * 0.6f, Mathf.Sin(angle) * radius * 0.6f), 0.025f, rim, 8);
                }
                Rot(ModelKit.Cylinder(wheel, "HubCap", radius * 0.18f, 0.027f, new Vector3(side * (width / 2f + 0.028f), 0f, 0f), rim), 0f, 0f, Mathf.PI / 2f);
            }
            return wheel;
        }

        static Transform BicycleWheel(Transform parent, string name, Vector3 center, Material tire, Material rim)
        {
            Transform wheel = ModelKit.Node(parent, name, center);
            Rot(ModelKit.Torus(wheel, "Tire", 0.335f, 0.43f, 32, 8, Vector3.zero, tire), 0f, 0f, Mathf.PI / 2f);
            Rot(ModelKit.Torus(wheel, "Rim", 0.3f, 0.328f, 32, 8, Vector3.zero, rim), 0f, 0f, Mathf.PI / 2f);
            Rot(ModelKit.Cylinder(wheel, "WheelHub", 0.055f, 0.17f, Vector3.zero, rim), 0f, 0f, Mathf.PI / 2f);
            for (int spoke = 0; spoke < 12; spoke++)
            {
                float angle = spoke * GS.TAU / 12f;
                ModelKit.Tube(wheel, "Spoke", new Vector3(spoke % 2 == 0 ? 0.035f : -0.035f, 0f, 0f), new Vector3(0f, Mathf.Cos(angle) * 0.315f, Mathf.Sin(angle) * 0.315f), 0.006f, rim, 6);
            }
            ModelKit.Box(wheel, "WheelReflector", new Vector3(0.022f, 0.075f, 0.12f), new Vector3(0.035f, 0.205f, 0f), M("f2cb72"), 0.005f);
            return wheel;
        }

        void BuildRider()
        {
            _rider = ModelKit.Node(_visual, "SeatedCourier", Vector3.zero);
            _outfit = new OutfitRig();
            Transform r = _rider;
            Material jacket = _outfit.Outfit["jacket"];
            Material light = _outfit.Outfit["light"];
            Material cap = _outfit.Outfit["cap"];
            Material pants = _outfit.Outfit["pants"];
            Material eyes = M("213044");
            Material skin = M("efb886");
            Material hair = M("47332e");
            Material cream = M("f0f1eb");
            Material badge = M("f2cd86");
            Rot(ModelKit.Box(r, "Jacket", new Vector3(0.58f, 0.54f, 0.38f), new Vector3(0f, 1.49f, 0.1f), jacket, 0.09f), -0.22f, 0f, 0f);
            ModelKit.Box(r, "TrouserHips", new Vector3(0.46f, 0.16f, 0.32f), new Vector3(0f, 1.17f, 0.27f), pants, 0.06f);
            _outfit.BuildBackpacks(r, new Vector3(0f, 1.48f, 0.4f), new Vector3(0.9f, 0.88f, 0.96f), badge, cream);
            foreach (float side in new[] { -1f, 1f })
            {
                _outfit.Straps.Add(ModelKit.Box(r, "BackpackStrap", new Vector3(0.05f, 0.39f, 0.022f), new Vector3(side * 0.22f, 1.5f, -0.1f), _outfit.BagColor, 0.01f));
                ModelKit.Tube(r, "UpperArm", new Vector3(side * 0.3f, 1.66f, 0.02f), new Vector3(side * 0.34f, 1.45f, -0.31f), 0.093f, jacket);
                ModelKit.Tube(r, "LowerArm", new Vector3(side * 0.34f, 1.45f, -0.31f), new Vector3(side * 0.37f, 1.39f, -0.73f), 0.08f, light);
                ModelKit.Ellipsoid(r, "Hand", new Vector3(0.14f, 0.13f, 0.16f), new Vector3(side * 0.37f, 1.39f, -0.73f), skin);
                _upperLegs.Add(ModelKit.Tube(r, "UpperLeg", Vector3.zero, Vector3.up, 0.098f, pants));
                _lowerLegs.Add(ModelKit.Tube(r, "LowerLeg", Vector3.zero, Vector3.up, 0.085f, pants));
                _feet.Add(ModelKit.Box(r, "RiderShoe", new Vector3(0.23f, 0.13f, 0.33f), Vector3.zero, cream, 0.045f));
            }
            ModelKit.Ellipsoid(r, "Neck", new Vector3(0.16f, 0.19f, 0.17f), new Vector3(0f, 1.78f, -0.01f), skin);
            ModelKit.Ellipsoid(r, "Head", new Vector3(0.39f, 0.42f, 0.35f), new Vector3(0f, 1.96f, -0.025f), skin);
            ModelKit.Ellipsoid(r, "Hair", new Vector3(0.38f, 0.18f, 0.35f), new Vector3(0f, 2.075f, -0.005f), hair);
            ModelKit.Ellipsoid(r, "Cap", new Vector3(0.43f, 0.2f, 0.4f), new Vector3(0f, 2.145f, -0.01f), cap);
            ModelKit.Ellipsoid(r, "CapPeak", new Vector3(0.35f, 0.035f, 0.23f), new Vector3(0f, 2.13f, -0.23f), cap);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Ellipsoid(r, "Ear", new Vector3(0.07f, 0.12f, 0.065f), new Vector3(side * 0.19f, 1.96f, -0.01f), skin);
                ModelKit.Ellipsoid(r, "Eye", new Vector3(0.033f, 0.045f, 0.02f), new Vector3(side * 0.076f, 1.985f, -0.196f), eyes);
            }
            ModelKit.Ellipsoid(r, "Nose", new Vector3(0.05f, 0.046f, 0.05f), new Vector3(0f, 1.95f, -0.208f), skin);
            ModelKit.Box(r, "Smile", new Vector3(0.054f, 0.012f, 0.012f), new Vector3(0f, 1.9f, -0.195f), hair, 0.004f);
            Animate(0f);
        }
    }
}
