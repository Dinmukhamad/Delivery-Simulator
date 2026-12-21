using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Ограничения движения пешком (порт movement_limits из shift_director).</summary>
    public struct MovementLimits
    {
        public bool CanSprint;
        public bool CanJump;
        public float WalkSpeedMultiplier;

        public static MovementLimits Default { get { return new MovementLimits { CanSprint = true, CanJump = true, WalkSpeedMultiplier = 1f }; } }
    }

    /// <summary>Клавиши игры — как _define_input() в main.gd.</summary>
    public static class Keys
    {
        public static float Horizontal()
        {
            return (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
        }

        /// <summary>Вперёд = +1 (W), назад = -1 (S).</summary>
        public static float Forward()
        {
            return (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
        }

        public static bool Back() { return Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow); }
        public static bool Sprint() { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift); }
        public static bool Jump() { return Input.GetKey(KeyCode.Space); }
        public static bool JumpDown() { return Input.GetKeyDown(KeyCode.Space); }
        public static bool Descend() { return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl); }
        public static bool Fire() { return Input.GetMouseButton(0); }
    }

    /// <summary>Камера на «пружинной штанге» за курьером: порт CameraPivot/SpringArm3D из player.gd.</summary>
    public sealed class CameraRig : MonoBehaviour
    {
        public Camera Camera;
        public float Yaw;
        public float Pitch = -18f * Mathf.Deg2Rad;
        public float Sensitivity = 1f;
        public bool MouseEnabled;
        float _length = 4.5f;
        Vector3 _anchor;

        public static CameraRig Create()
        {
            var go = new GameObject("CourierCamera");
            go.tag = "MainCamera";
            var rig = go.AddComponent<CameraRig>();
            rig.Camera = go.AddComponent<Camera>();
            rig.Camera.fieldOfView = 65f;
            rig.Camera.nearClipPlane = 0.1f;
            rig.Camera.farClipPlane = 250f;
            rig.Camera.clearFlags = CameraClearFlags.Skybox;
            go.AddComponent<AudioListener>();
            return rig;
        }

        void Update()
        {
            if (!MouseEnabled || Cursor.lockState != CursorLockMode.Locked)
            {
                return;
            }
            // Ось Mouse X/Y в Input Manager по умолчанию = пиксели × 0.1.
            float dx = Input.GetAxisRaw("Mouse X") * 10f;
            float dy = -Input.GetAxisRaw("Mouse Y") * 10f;
            Yaw -= dx * 0.0026f * Sensitivity;
            Pitch -= dy * 0.0026f * Sensitivity;
            Pitch = Mathf.Clamp(Pitch, -70f * Mathf.Deg2Rad, 25f * Mathf.Deg2Rad);
        }

        /// <summary>anchor — точка вращения в игровых координатах.</summary>
        public void Place(Vector3 anchor, float targetLength, float delta, bool snap)
        {
            float blend = snap ? 1f : 1f - Mathf.Exp(-8f * delta);
            _length = Mathf.Lerp(_length, targetLength, blend);
            _anchor = anchor;
            Quaternion rotation = GS.Euler(Pitch, Yaw, 0f);
            Vector3 origin = GS.U(_anchor);
            Vector3 back = rotation * Vector3.back;
            float distance = _length;
            RaycastHit hit;
            if (Physics.SphereCast(origin, 0.25f, back, out hit, _length, Layers.SolidMask, QueryTriggerInteraction.Ignore))
            {
                distance = Mathf.Max(0f, hit.distance - 0.08f);
            }
            transform.SetPositionAndRotation(origin + back * distance, rotation);
        }
    }

    /// <summary>Курьер пешком — порт player.gd (CharacterBody3D → CharacterController).</summary>
    public sealed class CourierController : MonoBehaviour
    {
        public const float WalkSpeed = 4.5f;
        public const float RunSpeed = 8.5f;
        public const float Gravity = 24f;
        public const float JumpSpeed = 5.8f;

        public CameraRig Rig;
        public bool ControlsEnabled;
        public bool IsCarrying { get; private set; }
        public VehicleController RidingVehicle { get; private set; }
        public MovementLimits Limits = MovementLimits.Default;
        public readonly OutfitRig Outfit = new OutfitRig();

        CharacterController _body;
        Vector3 _velocity;
        Transform _visual;
        Transform _leftLeg, _rightLeg, _leftKnee, _rightKnee, _leftArm, _rightArm, _leftElbow, _rightElbow, _parcel;
        Vector3 _eLeftLeg, _eRightLeg, _eLeftKnee, _eRightKnee, _eLeftArm, _eRightArm, _eLeftElbow, _eRightElbow;
        float _visualYaw = Mathf.PI;
        float _visualPitch;
        float _gaitPhase;
        float _cameraHeight = 1.5f;
        Vector3 _cameraFollow;
        bool _cameraFollowInitialized;
        Vector3 _spawn;
        bool _spawnInitialized;

        // Сетевой (чужой) курьер: без физики и ввода, плавно догоняет позу от Host.
        public bool IsRemote { get; private set; }
        Vector3 _remoteTarget;
        float _remoteTargetYaw = Mathf.PI;
        bool _remoteGrounded = true;
        bool _remotePoseInitialized;
        WorldLabel _identityLabel;
        string _identityName = "";

        public bool IsRiding { get { return RidingVehicle != null; } }
        public float FacingYaw { get { return _visualYaw; } }
        public string IdentityName { get { return _identityName; } }
        public bool Grounded
        {
            get { return IsRemote ? _remoteGrounded : _body != null && _body.enabled && _body.isGrounded; }
        }
        public Vector3 Velocity { get { return _velocity; } }

        public Vector3 GamePosition
        {
            get { return GS.G(transform.position); }
        }

        public static CourierController Create(Vector3 gamePosition)
        {
            var go = new GameObject("Courier");
            go.layer = Layers.Player;
            go.transform.position = GS.U(gamePosition);
            var courier = go.AddComponent<CourierController>();
            courier._body = go.AddComponent<CharacterController>();
            courier._body.radius = 0.35f;
            courier._body.height = 2f;
            courier._body.center = new Vector3(0f, 1f, 0f);
            courier._body.slopeLimit = 48f;
            courier._body.stepOffset = 0.3f;
            courier._body.skinWidth = 0.03f;
            courier.BuildCourier();
            courier.Rig = CameraRig.Create();
            courier.BuildIdentityLabel();
            courier.UpdateRidingVisibility();
            courier.ApplyVisualRotation();
            return courier;
        }

        /// <summary>Курьер другого игрока: без коллизий, камеры и управления (порт configure_remote).</summary>
        public static CourierController CreateRemote(Vector3 gamePosition, string displayName, int colorIndex)
        {
            var go = new GameObject("RemoteCourier");
            go.layer = Layers.Player;
            go.transform.position = GS.U(gamePosition);
            var courier = go.AddComponent<CourierController>();
            courier.IsRemote = true;
            courier._body = go.AddComponent<CharacterController>();
            courier._body.enabled = false;
            courier.BuildCourier();
            foreach (Collider collider in go.GetComponentsInChildren<Collider>())
            {
                collider.enabled = false;
            }
            courier.BuildIdentityLabel();
            courier._remoteTarget = gamePosition;
            courier._remotePoseInitialized = true;
            courier.SetNetworkIdentity(displayName, colorIndex);
            courier.UpdateRidingVisibility();
            courier.ApplyVisualRotation();
            return courier;
        }

        void BuildIdentityLabel()
        {
            _identityLabel = WorldLabel.Create(transform, "", transform.position + Vector3.up * 2.35f, Quaternion.identity, 0.29f, Color.white, GS.Hex("182331"), true, 0f);
            _identityLabel.gameObject.SetActive(false);
        }

        /// <summary>Ник над курьером (и в одиночной смене, и в LAN).</summary>
        public void SetNetworkIdentity(string displayName, int colorIndex)
        {
            _identityName = displayName ?? "";
            if (_identityLabel != null)
            {
                _identityLabel.Text = _identityName;
            }
            UpdateRidingVisibility();
        }

        public void SetControlsEnabled(bool enabled)
        {
            ControlsEnabled = enabled;
            if (!enabled)
            {
                _velocity.x = 0f;
                _velocity.z = 0f;
            }
            if (Rig != null)
            {
                Rig.MouseEnabled = enabled;
            }
        }

        public void SetMouseCaptured(bool captured)
        {
            bool locked = captured && ControlsEnabled;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        public void SetCarrying(bool carrying)
        {
            IsCarrying = carrying;
            ModelKit.SetVisible(_parcel, carrying && !IsRiding);
            if (IsRiding)
            {
                RidingVehicle.SetCarrying(carrying);
            }
        }

        public void SetRidingVehicle(VehicleController vehicle)
        {
            if (vehicle == RidingVehicle)
            {
                return;
            }
            RidingVehicle = vehicle;
            _velocity = Vector3.zero;
            _body.enabled = vehicle == null && !IsRemote;
            if (vehicle != null)
            {
                vehicle.SetCarrying(IsCarrying);
            }
            UpdateRidingVisibility();
        }

        void UpdateRidingVisibility()
        {
            ModelKit.SetVisible(_visual, !IsRiding);
            ModelKit.SetVisible(_parcel, IsCarrying && !IsRiding);
            if (_identityLabel != null)
            {
                bool show = !IsRiding && _identityName.Length > 0;
                if (_identityLabel.gameObject.activeSelf != show)
                {
                    _identityLabel.gameObject.SetActive(show);
                }
            }
        }

        // --- Сеть --------------------------------------------------------------------------------

        /// <summary>Поза для Host. На транспорте — поза транспорта (порт get_network_pose).</summary>
        public Dictionary<string, object> NetworkPose()
        {
            if (IsRiding)
            {
                Dictionary<string, object> vehiclePose = RidingVehicle.NetworkPose();
                vehiclePose["carrying"] = IsCarrying;
                return vehiclePose;
            }
            return new Dictionary<string, object>
            {
                { "position", NetCodec.Vec(GamePosition) }, { "yaw", (double)_visualYaw }, { "velocity", NetCodec.Vec(_velocity) },
                { "grounded", Grounded }, { "carrying", IsCarrying },
            };
        }

        public void ApplyNetworkPose(Dictionary<string, object> pose)
        {
            if (!IsRemote)
            {
                return;
            }
            Vector3 value;
            if (NetCodec.TryVec(Cfg.Get(pose, "position"), out value))
            {
                _remoteTarget = value;
                _remotePoseInitialized = true;
            }
            object yaw = Cfg.Get(pose, "yaw");
            if (Cfg.IsNumber(yaw) && GS.Finite((float)Cfg.Num(yaw, 0)))
            {
                _remoteTargetYaw = (float)Cfg.Num(yaw, 0);
            }
            if (NetCodec.TryVec(Cfg.Get(pose, "velocity"), out value))
            {
                _velocity = value;
            }
            if (Cfg.Get(pose, "grounded") is bool)
            {
                _remoteGrounded = (bool)pose["grounded"];
            }
            if (Cfg.Get(pose, "carrying") is bool)
            {
                SetCarrying((bool)pose["carrying"]);
            }
        }

        /// <summary>Поправка Host: курьер и его транспорт ставятся точно в подтверждённую точку.</summary>
        public void CorrectNetworkPosition(Vector3 gamePosition)
        {
            if (!GS.Finite(gamePosition))
            {
                return;
            }
            if (IsRiding)
            {
                RidingVehicle.Teleport(gamePosition, RidingVehicle.Yaw);
            }
            Teleport(gamePosition);
            if (IsRemote)
            {
                _remoteTarget = gamePosition;
                _remotePoseInitialized = true;
            }
        }

        public void SetSensitivity(float multiplier)
        {
            if (Rig != null)
            {
                Rig.Sensitivity = Mathf.Clamp(multiplier, 0.2f, 3f);
            }
        }

        public float ViewYaw { get { return Rig != null ? Rig.Yaw : 0f; } }

        public void SetViewDirection(float yaw)
        {
            if (Rig != null)
            {
                Rig.Yaw = yaw;
            }
            _remoteTargetYaw = yaw;
            _visualYaw = yaw;
            ApplyVisualRotation();
        }

        public void ResetAt(Vector3 gamePosition)
        {
            SetRidingVehicle(null);
            _spawn = gamePosition;
            _spawnInitialized = true;
            Teleport(gamePosition);
        }

        public void Teleport(Vector3 gamePosition)
        {
            bool wasEnabled = _body.enabled;
            _body.enabled = false;
            transform.position = GS.U(gamePosition);
            _body.enabled = wasEnabled;
            _velocity = Vector3.zero;
            _cameraFollowInitialized = false;
        }

        public void ApplyAppearance(Appearance appearance)
        {
            Outfit.Apply(appearance);
        }

        void Update()
        {
            float delta = Mathf.Min(Time.deltaTime, 0.05f);
            if (RidingVehicle == null && !_body.enabled && !IsRemote)
            {
                _body.enabled = true;
            }
            if (IsRiding)
            {
                // Курьер повторяет полную позу транспорта, без гравитации и анимации ног.
                transform.position = RidingVehicle.transform.position;
                _velocity = RidingVehicle.GameVelocity;
                return;
            }
            if (IsRemote)
            {
                if (!_remotePoseInitialized)
                {
                    _remoteTarget = GamePosition;
                    _remotePoseInitialized = true;
                }
                transform.position = Vector3.Lerp(transform.position, GS.U(_remoteTarget), 1f - Mathf.Exp(-18f * delta));
                _visualYaw = GS.LerpAngle(_visualYaw, _remoteTargetYaw, 1f - Mathf.Exp(-14f * delta));
                Animate(delta, new Vector2(_velocity.x, _velocity.z).magnitude > WalkSpeed + 0.1f);
                return;
            }
            if (!_spawnInitialized)
            {
                _spawn = GamePosition;
                _spawnInitialized = true;
            }
            Vector2 input = Vector2.zero;
            if (ControlsEnabled)
            {
                input = new Vector2(Keys.Horizontal(), -Keys.Forward());
                if (input.sqrMagnitude > 1f)
                {
                    input.Normalize();
                }
            }
            float yaw = Rig != null ? Rig.Yaw : 0f;
            Vector3 direction = Quaternion.AngleAxis(yaw * Mathf.Rad2Deg, Vector3.up) * new Vector3(input.x, 0f, input.y);
            bool running = ControlsEnabled && Keys.Sprint() && Limits.CanSprint;
            float speed = (running ? RunSpeed : WalkSpeed) * Limits.WalkSpeedMultiplier;
            _velocity.x = direction.x * speed;
            _velocity.z = direction.z * speed;
            bool grounded = _body.isGrounded;
            if (!grounded)
            {
                _velocity.y -= Gravity * delta;
            }
            else if (_velocity.y < 0f)
            {
                _velocity.y = -0.1f;
            }
            if (ControlsEnabled && grounded && Keys.JumpDown() && Limits.CanJump)
            {
                _velocity.y = JumpSpeed;
            }
            // Небольшое прижатие к земле повторяет floor_snap_length из Godot.
            Vector3 motion = GS.U(_velocity) * delta;
            if (grounded && _velocity.y <= 0f)
            {
                motion.y -= 0.3f * delta * 10f;
            }
            CollisionFlags flags = _body.Move(motion);
            if ((flags & CollisionFlags.Above) != 0 && _velocity.y > 0f)
            {
                _velocity.y = 0f;
            }
            if (transform.position.y < -10f)
            {
                ResetAt(_spawn);
                return;
            }
            if (direction.sqrMagnitude > 0.001f)
            {
                float target = Mathf.Atan2(-direction.x, -direction.z);
                _visualYaw = GS.LerpAngle(_visualYaw, target, 1f - Mathf.Exp(-14f * delta));
            }
            Animate(delta, running);
        }

        void LateUpdate()
        {
            if (IsRiding)
            {
                // Транспорт мог сдвинуться после курьера в этом кадре.
                transform.position = RidingVehicle.transform.position;
            }
            if (Rig == null)
            {
                return;
            }
            float delta = Mathf.Min(Time.deltaTime, 0.05f);
            float targetDistance = 4.5f;
            float targetHeight = 1.5f;
            bool aircraft = false;
            if (IsRiding && RidingVehicle.Definition != null)
            {
                VehicleDef definition = RidingVehicle.Definition;
                aircraft = definition.IsAirplane;
                targetDistance = aircraft ? 10f : 6f;
                targetHeight = aircraft ? 2.2f : 1.7f;
                if (definition.CameraDistance > 0f)
                {
                    targetDistance = definition.CameraDistance;
                }
                if (definition.CameraHeight > 0f)
                {
                    targetHeight = definition.CameraHeight;
                }
            }
            float blend = 1f - Mathf.Exp(-8f * delta);
            _cameraHeight = Mathf.Lerp(_cameraHeight, targetHeight, blend);
            Vector3 target = GamePosition + Vector3.up * _cameraHeight;
            if (aircraft && _cameraFollowInitialized)
            {
                _cameraFollow = Vector3.Lerp(_cameraFollow, target, 1f - Mathf.Exp(-16f * delta));
            }
            else
            {
                _cameraFollow = target;
            }
            bool snap = !_cameraFollowInitialized;
            _cameraFollowInitialized = true;
            Rig.Place(_cameraFollow, targetDistance, delta, snap);
        }

        void ApplyVisualRotation()
        {
            if (_visual != null)
            {
                ModelKit.SetEuler(_visual, new Vector3(_visualPitch, _visualYaw, 0f));
            }
        }

        void Animate(float delta, bool running)
        {
            float horizontal = new Vector2(_velocity.x, _velocity.z).magnitude;
            bool walking = horizontal > 0.1f && Grounded;
            float stride = 0f;
            float swing = 0f;
            if (walking)
            {
                _gaitPhase += delta * (running ? 14f : 10f);
                stride = Mathf.Sin(_gaitPhase) * (running ? 0.7f : 0.45f);
                swing = Mathf.Cos(_gaitPhase);
            }
            float blend = 1f - Mathf.Exp(-16f * delta);
            _eLeftLeg.x = Mathf.Lerp(_eLeftLeg.x, stride, blend);
            _eRightLeg.x = Mathf.Lerp(_eRightLeg.x, -stride, blend);
            float knee = walking ? (running ? 1.1f : 0.75f) : 0f;
            _eLeftKnee.x = Mathf.Lerp(_eLeftKnee.x, -(0.05f + Mathf.Max(0f, swing) * knee), blend);
            _eRightKnee.x = Mathf.Lerp(_eRightKnee.x, -(0.05f + Mathf.Max(0f, -swing) * knee), blend);
            ModelKit.SetPosition(_visual, new Vector3(0f, walking ? Mathf.Abs(Mathf.Sin(_gaitPhase)) * 0.035f : 0f, 0f));
            _visualPitch = Mathf.Lerp(_visualPitch, walking && running ? -0.08f : 0f, blend * 0.5f);
            if (IsCarrying)
            {
                _eLeftArm.x = Mathf.Lerp(_eLeftArm.x, 0.6f, blend);
                _eRightArm.x = Mathf.Lerp(_eRightArm.x, 0.6f, blend);
                _eLeftArm.z = Mathf.Lerp(_eLeftArm.z, 0.2f, blend);
                _eRightArm.z = Mathf.Lerp(_eRightArm.z, -0.2f, blend);
                _eLeftElbow.x = Mathf.Lerp(_eLeftElbow.x, 1f, blend);
                _eRightElbow.x = Mathf.Lerp(_eRightElbow.x, 1f, blend);
            }
            else
            {
                _eLeftArm.x = Mathf.Lerp(_eLeftArm.x, -stride * 0.8f, blend);
                _eRightArm.x = Mathf.Lerp(_eRightArm.x, stride * 0.8f, blend);
                _eLeftArm.z = Mathf.Lerp(_eLeftArm.z, 0.1f, blend);
                _eRightArm.z = Mathf.Lerp(_eRightArm.z, -0.1f, blend);
                float elbowBase = running ? 0.35f : 0.18f;
                _eLeftElbow.x = Mathf.Lerp(_eLeftElbow.x, elbowBase + Mathf.Max(0f, -stride) * 0.6f, blend);
                _eRightElbow.x = Mathf.Lerp(_eRightElbow.x, elbowBase + Mathf.Max(0f, stride) * 0.6f, blend);
            }
            ModelKit.SetEuler(_leftLeg, _eLeftLeg);
            ModelKit.SetEuler(_rightLeg, _eRightLeg);
            ModelKit.SetEuler(_leftKnee, _eLeftKnee);
            ModelKit.SetEuler(_rightKnee, _eRightKnee);
            ModelKit.SetEuler(_leftArm, _eLeftArm);
            ModelKit.SetEuler(_rightArm, _eRightArm);
            ModelKit.SetEuler(_leftElbow, _eLeftElbow);
            ModelKit.SetEuler(_rightElbow, _eRightElbow);
            ApplyVisualRotation();
        }

        void BuildCourier()
        {
            _visual = ModelKit.Node(transform, "CourierVisual", Vector3.zero);
            Transform v = _visual;
            Material jacket = Outfit.Outfit["jacket"];
            Material dark = Outfit.Outfit["dark"];
            Material light = Outfit.Outfit["light"];
            Material cap = Outfit.Outfit["cap"];
            Material pants = Outfit.Outfit["pants"];
            Material bag = Outfit.BagColor;
            Material skin = Mats.Lit(GS.Hex("efb886"), 0.85f);
            Material cheeks = Mats.Lit(GS.Hex("e89d7f"), 0.85f);
            Material shoes = Mats.Lit(GS.Hex("f0f1eb"), 0.85f);
            Material hair = Mats.Lit(GS.Hex("47332e"), 0.85f);
            Material eyes = Mats.Lit(GS.Hex("232b36"), 0.85f);
            Material cardboard = Mats.Lit(GS.Hex("ca9861"), 0.85f);
            Material tape = Mats.Lit(GS.Hex("f2cd86"), 0.85f);
            Material ink = Mats.Lit(GS.Hex("705544"), 0.85f);

            ModelKit.Box(v, "Jacket", new Vector3(0.5f, 0.56f, 0.34f), new Vector3(0f, 1.235f, 0f), jacket, 0.15f);
            ModelKit.Ellipsoid(v, "JacketChest", new Vector3(0.54f, 0.3f, 0.37f), new Vector3(0f, 1.39f, 0f), jacket);
            ModelKit.Box(v, "JacketHem", new Vector3(0.48f, 0.08f, 0.33f), new Vector3(0f, 0.985f, 0f), dark, 0.04f);
            ModelKit.Ellipsoid(v, "Collar", new Vector3(0.3f, 0.085f, 0.27f), new Vector3(0f, 1.535f, 0f), dark);
            ModelKit.Box(v, "JacketZip", new Vector3(0.02f, 0.44f, 0.014f), new Vector3(0f, 1.25f, -0.185f), shoes);
            ModelKit.Box(v, "ZipPull", new Vector3(0.035f, 0.05f, 0.017f), new Vector3(0f, 1.45f, -0.21f), tape);
            ModelKit.Box(v, "CourierBadge", new Vector3(0.13f, 0.075f, 0.018f), new Vector3(-0.12f, 1.41f, -0.19f), tape, 0.014f);
            ModelKit.Box(v, "BadgeParcel", new Vector3(0.04f, 0.035f, 0.008f), new Vector3(-0.15f, 1.41f, -0.2f), dark, 0.006f);
            ModelKit.Box(v, "BadgeLine", new Vector3(0.045f, 0.009f, 0.007f), new Vector3(-0.095f, 1.418f, -0.2f), dark);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Ellipsoid(v, "Shoulder", new Vector3(0.17f, 0.17f, 0.25f), new Vector3(side * 0.25f, 1.47f, 0f), jacket);
                ModelKit.Box(v, "ChestPocket", new Vector3(0.13f, 0.11f, 0.024f), new Vector3(side * 0.125f, 1.15f, -0.172f), light, 0.02f);
                ModelKit.Box(v, "PocketWelt", new Vector3(0.11f, 0.012f, 0.009f), new Vector3(side * 0.125f, 1.195f, -0.187f), dark);
                Outfit.Straps.Add(ModelKit.Box(v, "BackpackFrontStrap", new Vector3(0.045f, 0.43f, 0.022f), new Vector3(side * 0.19f, 1.26f, -0.18f), bag, 0.009f));
                Outfit.Straps.Add(ModelKit.Box(v, "BackpackShoulderStrap", new Vector3(0.047f, 0.036f, 0.36f), new Vector3(side * 0.19f, 1.545f, 0.025f), bag, 0.012f));
                Outfit.Straps.Add(ModelKit.Box(v, "StrapBuckle", new Vector3(0.052f, 0.04f, 0.028f), new Vector3(side * 0.19f, 1.2f, -0.195f), tape, 0.008f));
            }
            ModelKit.Ellipsoid(v, "Neck", new Vector3(0.18f, 0.2f, 0.19f), new Vector3(0f, 1.57f, 0f), skin);
            ModelKit.Ellipsoid(v, "Head", new Vector3(0.4f, 0.43f, 0.365f), new Vector3(0f, 1.765f, -0.006f), skin);
            ModelKit.Ellipsoid(v, "Hair", new Vector3(0.392f, 0.18f, 0.357f), new Vector3(0f, 1.89f, 0.015f), hair);
            foreach (float side in new[] { -1f, 1f })
            {
                ModelKit.Ellipsoid(v, "Ear", new Vector3(0.067f, 0.12f, 0.07f), new Vector3(side * 0.19f, 1.765f, -0.005f), skin);
                ModelKit.Ellipsoid(v, "EarInset", new Vector3(0.018f, 0.06f, 0.025f), new Vector3(side * 0.221f, 1.768f, -0.021f), cheeks);
                ModelKit.Ellipsoid(v, "Eye", new Vector3(0.037f, 0.049f, 0.019f), new Vector3(side * 0.077f, 1.801f, -0.181f), eyes);
                ModelKit.Ellipsoid(v, "EyeHighlight", new Vector3(0.01f, 0.013f, 0.006f), new Vector3(side * 0.077f - 0.006f, 1.81f, -0.192f), shoes);
                Transform brow = ModelKit.Box(v, "Eyebrow", new Vector3(0.063f, 0.014f, 0.012f), new Vector3(side * 0.077f, 1.85f, -0.164f), hair, 0.006f);
                ModelKit.SetEuler(brow, new Vector3(0f, 0f, side * -0.1f));
                ModelKit.Ellipsoid(v, "Cheek", new Vector3(0.042f, 0.025f, 0.012f), new Vector3(side * 0.122f, 1.742f, -0.149f), cheeks);
            }
            ModelKit.Ellipsoid(v, "Nose", new Vector3(0.053f, 0.047f, 0.05f), new Vector3(0f, 1.765f, -0.19f), skin);
            ModelKit.Box(v, "Smile", new Vector3(0.058f, 0.011f, 0.011f), new Vector3(0f, 1.711f, -0.184f), hair, 0.004f);
            ModelKit.Ellipsoid(v, "Cap", new Vector3(0.433f, 0.205f, 0.405f), new Vector3(0f, 1.948f, 0.008f), cap);
            ModelKit.Ellipsoid(v, "CapPeak", new Vector3(0.355f, 0.032f, 0.25f), new Vector3(0f, 1.941f, -0.213f), cap);
            ModelKit.Ellipsoid(v, "CapEmblem", new Vector3(0.069f, 0.047f, 0.015f), new Vector3(0f, 1.982f, -0.184f), tape);
            ModelKit.Box(v, "CapEmblemStripe", new Vector3(0.036f, 0.009f, 0.008f), new Vector3(0f, 1.982f, -0.196f), dark);
            Outfit.BuildBackpacks(v, new Vector3(0f, 1.26f, 0.31f), Vector3.one, tape, shoes);

            ModelKit.Box(v, "TrouserHips", new Vector3(0.44f, 0.18f, 0.29f), new Vector3(0f, 0.93f, 0f), pants, 0.075f);
            _leftLeg = ModelKit.Node(v, "LeftLeg", new Vector3(-0.115f, 0.92f, 0f));
            _rightLeg = ModelKit.Node(v, "RightLeg", new Vector3(0.115f, 0.92f, 0f));
            _leftKnee = ModelKit.Node(_leftLeg, "LeftKnee", new Vector3(0f, -0.4f, 0f));
            _rightKnee = ModelKit.Node(_rightLeg, "RightKnee", new Vector3(0f, -0.4f, 0f));
            foreach (Transform leg in new[] { _leftLeg, _rightLeg })
            {
                ModelKit.Capsule(leg, "Trousers", new Vector3(0.21f, 0.46f, 0.22f), new Vector3(0f, -0.19f, 0f), pants);
            }
            foreach (Transform knee in new[] { _leftKnee, _rightKnee })
            {
                ModelKit.Capsule(knee, "Shin", new Vector3(0.175f, 0.44f, 0.185f), new Vector3(0f, -0.18f, 0f), pants);
                ModelKit.Box(knee, "TrouserCuff", new Vector3(0.19f, 0.055f, 0.2f), new Vector3(0f, -0.33f, 0f), pants, 0.024f);
                ModelKit.Box(knee, "Shoe", new Vector3(0.2f, 0.13f, 0.3f), new Vector3(0f, -0.405f, -0.035f), shoes, 0.06f);
                ModelKit.Ellipsoid(knee, "ShoeToe", new Vector3(0.195f, 0.115f, 0.17f), new Vector3(0f, -0.418f, -0.165f), shoes);
                ModelKit.Box(knee, "ShoeSole", new Vector3(0.21f, 0.035f, 0.36f), new Vector3(0f, -0.46f, -0.07f), pants, 0.016f);
                ModelKit.Box(knee, "ShoeTongue", new Vector3(0.1f, 0.018f, 0.12f), new Vector3(0f, -0.338f, -0.07f), tape, 0.008f);
                for (int lace = 0; lace < 3; lace++)
                {
                    ModelKit.Box(knee, "ShoeLace", new Vector3(0.11f, 0.013f, 0.015f), new Vector3(0f, -0.345f - lace * 0.012f, -0.11f - lace * 0.035f), dark);
                }
            }
            _leftArm = ModelKit.Node(v, "LeftArm", new Vector3(-0.32f, 1.46f, 0f));
            _rightArm = ModelKit.Node(v, "RightArm", new Vector3(0.32f, 1.46f, 0f));
            _leftElbow = ModelKit.Node(_leftArm, "LeftElbow", new Vector3(0f, -0.3f, 0f));
            _rightElbow = ModelKit.Node(_rightArm, "RightElbow", new Vector3(0f, -0.3f, 0f));
            foreach (Transform arm in new[] { _leftArm, _rightArm })
            {
                ModelKit.Capsule(arm, "Sleeve", new Vector3(0.18f, 0.36f, 0.19f), new Vector3(0f, -0.14f, 0f), jacket);
            }
            for (int index = 0; index < 2; index++)
            {
                Transform elbow = index == 0 ? _leftElbow : _rightElbow;
                float inward = index == 0 ? 1f : -1f;
                ModelKit.Capsule(elbow, "Forearm", new Vector3(0.155f, 0.3f, 0.165f), new Vector3(0f, -0.12f, 0f), jacket);
                ModelKit.Box(elbow, "SleeveCuff", new Vector3(0.17f, 0.05f, 0.18f), new Vector3(0f, -0.26f, 0f), dark, 0.022f);
                ModelKit.Ellipsoid(elbow, "Hand", new Vector3(0.13f, 0.15f, 0.14f), new Vector3(0f, -0.33f, 0f), skin);
                ModelKit.Ellipsoid(elbow, "Thumb", new Vector3(0.05f, 0.075f, 0.05f), new Vector3(inward * 0.05f, -0.3f, -0.05f), skin);
            }
            _parcel = ModelKit.Node(v, "CarriedParcel", new Vector3(0f, 1.08f, -0.52f));
            ModelKit.Box(_parcel, "Box", new Vector3(0.48f, 0.34f, 0.36f), Vector3.zero, cardboard, 0.028f);
            ModelKit.Box(_parcel, "TopTape", new Vector3(0.067f, 0.007f, 0.322f), new Vector3(0f, 0.172f, 0f), tape);
            ModelKit.Box(_parcel, "FrontTape", new Vector3(0.067f, 0.288f, 0.007f), new Vector3(0f, 0f, -0.182f), tape);
            ModelKit.Box(_parcel, "ShippingLabel", new Vector3(0.137f, 0.105f, 0.009f), new Vector3(-0.12f, 0.034f, -0.185f), shoes, 0.008f);
            ModelKit.Box(_parcel, "LabelAddress", new Vector3(0.096f, 0.009f, 0.007f), new Vector3(-0.12f, 0.063f, -0.193f), ink);
            for (int stripe = 0; stripe < 8; stripe++)
            {
                float width = stripe % 3 == 0 ? 0.003f : 0.006f;
                ModelKit.Box(_parcel, "LabelBarcode", new Vector3(width, 0.025f, 0.007f), new Vector3(-0.161f + stripe * 0.012f, 0.027f, -0.193f), ink);
            }
            ModelKit.Box(_parcel, "ParcelSideMark", new Vector3(0.008f, 0.08f, 0.055f), new Vector3(0.242f, 0.017f, 0.035f), ink);
            ModelKit.SetVisible(_parcel, IsCarrying);
            ModelKit.SetLayerRecursively(_visual.gameObject, Layers.Player);
        }
    }
}
