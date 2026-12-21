using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Эффекты воздушного боя — порт combat_effects.gd: трассер, вспышка у ствола, искры при попадании
    /// и падающий сбитый самолёт с дымом. Эффекты не владеют физикой, уроном или состоянием игроков.
    /// </summary>
    public sealed class CombatEffects : MonoBehaviour
    {
        const int MaxShots = 16;
        const int MaxWrecks = 8;
        const float ShotSeconds = 0.16f;
        const float WreckSeconds = 2.1f;

        sealed class Shot
        {
            public Transform Root;
            public Transform Tracer;
            public Transform Flash;
            public readonly List<Transform> Sparks = new List<Transform>();
            public float Age;
            public bool Active;
            public bool Hit;
            public Vector3 Endpoint;
        }

        sealed class Wreck
        {
            public Transform Root;
            public Transform Plane;
            public Transform Burst;
            public readonly List<Transform> Smoke = new List<Transform>();
            public float Age;
            public bool Active;
            public Vector3 Origin;
            public Vector3 Direction;
            public float Yaw;
        }

        readonly List<Shot> _shots = new List<Shot>();
        readonly List<Wreck> _wrecks = new List<Wreck>();
        Material _flash;
        Material _tracer;
        Material _spark;
        Material _wreckMaterial;
        Material _smoke;

        public static CombatEffects Create()
        {
            return new GameObject("CombatEffects").AddComponent<CombatEffects>();
        }

        void Prepare()
        {
            if (_flash != null)
            {
                return;
            }
            _flash = Mats.Unlit(GS.Hex("ffca64"));
            _tracer = Mats.Unlit(GS.Hex("fff4b0"));
            _spark = Mats.Unlit(GS.Hex("ff8e39"));
            _wreckMaterial = Mats.Lit(GS.Hex("6a625b"), 0.9f);
            _smoke = Mats.Lit(GS.Hex("4b505b"), 0.9f);
        }

        static Transform MeshNode(Transform parent, string name, Mesh mesh, Material material)
        {
            Transform node = ModelKit.Node(parent, name, Vector3.zero);
            node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return node;
        }

        /// <summary>Только трассер (одиночный режим). false — выстрел слишком короткий или слишком длинный.</summary>
        public bool Show(Vector3 origin, Vector3 endpoint)
        {
            return Show(origin, endpoint, false, false, endpoint);
        }

        public bool Show(Vector3 origin, Vector3 endpoint, bool hit, bool destroyed, Vector3 targetPosition)
        {
            if (!Valid(origin) || !Valid(endpoint))
            {
                return false;
            }
            float distance = Vector3.Distance(origin, endpoint);
            if (distance < 0.01f || distance > 250f)
            {
                return false;
            }
            Prepare();
            Shot shot = ShotSlot();
            shot.Root.gameObject.SetActive(true);
            shot.Age = 0f;
            shot.Active = true;
            shot.Hit = hit;
            shot.Endpoint = endpoint;
            ModelKit.PlaceTube(shot.Tracer, origin, endpoint);
            shot.Tracer.localScale = new Vector3(0.07f, distance, 0.07f);
            ModelKit.SetPosition(shot.Flash, origin);
            shot.Flash.localScale = Vector3.one * 0.3f;
            foreach (Transform spark in shot.Sparks)
            {
                ModelKit.SetVisible(spark, hit);
                ModelKit.SetPosition(spark, endpoint);
                spark.localScale = Vector3.one * 0.15f;
            }
            if (destroyed && hit && Valid(targetPosition))
            {
                ShowWreck(targetPosition, (endpoint - origin) / distance);
            }
            return true;
        }

        public void Clear()
        {
            foreach (Shot shot in _shots)
            {
                shot.Active = false;
                shot.Root.gameObject.SetActive(false);
            }
            foreach (Wreck wreck in _wrecks)
            {
                wreck.Active = false;
                wreck.Root.gameObject.SetActive(false);
            }
        }

        Shot ShotSlot()
        {
            foreach (Shot shot in _shots)
            {
                if (!shot.Active)
                {
                    return shot;
                }
            }
            if (_shots.Count >= MaxShots)
            {
                // Если очередь выстрелов пришла одним пакетом, переиспользуем самый старый.
                Shot oldest = _shots[0];
                foreach (Shot candidate in _shots)
                {
                    if (candidate.Age > oldest.Age)
                    {
                        oldest = candidate;
                    }
                }
                return oldest;
            }
            var created = new Shot();
            created.Root = new GameObject("AircraftShotEffect").transform;
            created.Root.SetParent(transform, false);
            created.Tracer = MeshNode(created.Root, "Tracer", MeshKit.Cylinder(0.5f, 0.5f, 1f, 6), _tracer);
            created.Flash = MeshNode(created.Root, "MuzzleFlash", MeshKit.Sphere(), _flash);
            for (int index = 0; index < 4; index++)
            {
                created.Sparks.Add(MeshNode(created.Root, "HitSpark", MeshKit.Sphere(), _spark));
            }
            _shots.Add(created);
            return created;
        }

        void ShowWreck(Vector3 origin, Vector3 direction)
        {
            Wreck wreck = null;
            foreach (Wreck candidate in _wrecks)
            {
                if (!candidate.Active)
                {
                    wreck = candidate;
                    break;
                }
            }
            if (wreck == null)
            {
                if (_wrecks.Count >= MaxWrecks)
                {
                    wreck = _wrecks[0];
                    foreach (Wreck candidate in _wrecks)
                    {
                        if (candidate.Age > wreck.Age)
                        {
                            wreck = candidate;
                        }
                    }
                }
                else
                {
                    wreck = NewWreck();
                }
            }
            wreck.Root.gameObject.SetActive(true);
            wreck.Root.position = GS.U(origin);
            wreck.Active = true;
            wreck.Age = 0f;
            wreck.Origin = origin;
            wreck.Direction = direction;
            wreck.Yaw = Mathf.Atan2(-direction.x, -direction.z);
            ModelKit.SetEuler(wreck.Plane, new Vector3(0f, wreck.Yaw, 0f));
            wreck.Plane.localScale = Vector3.one;
            ModelKit.SetVisible(wreck.Burst, true);
            wreck.Burst.localScale = Vector3.one * 1.8f;
        }

        Wreck NewWreck()
        {
            var wreck = new Wreck();
            wreck.Root = new GameObject("FallingAircraftEffect").transform;
            wreck.Root.SetParent(transform, false);
            wreck.Plane = ModelKit.Node(wreck.Root, "DamagedAirframe", Vector3.zero);
            Transform fuselage = MeshNode(wreck.Plane, "RoundedFuselage", MeshKit.Sphere(), _wreckMaterial);
            fuselage.localScale = new Vector3(0.9f, 0.9f, 3.8f);
            ModelKit.SetPosition(fuselage, new Vector3(0f, 1f, 0f));
            Transform wing = MeshNode(wreck.Plane, "Wing", MeshKit.UnitBox(), _wreckMaterial);
            wing.localScale = new Vector3(5.8f, 0.17f, 1.25f);
            ModelKit.SetPosition(wing, new Vector3(0f, 1f, -0.25f));
            Transform tail = MeshNode(wreck.Plane, "Tail", MeshKit.UnitBox(), _wreckMaterial);
            tail.localScale = new Vector3(2.1f, 0.13f, 0.7f);
            ModelKit.SetPosition(tail, new Vector3(0f, 1.1f, 1.8f));
            for (int index = 0; index < 4; index++)
            {
                wreck.Smoke.Add(MeshNode(wreck.Root, "WreckSmokePuff", MeshKit.Sphere(), _smoke));
            }
            wreck.Burst = MeshNode(wreck.Root, "DestructionFlash", MeshKit.Sphere(), _flash);
            _wrecks.Add(wreck);
            return wreck;
        }

        void Update()
        {
            float step = Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
            foreach (Shot shot in _shots)
            {
                if (!shot.Active)
                {
                    continue;
                }
                shot.Age += step;
                if (shot.Age >= ShotSeconds)
                {
                    shot.Active = false;
                    shot.Root.gameObject.SetActive(false);
                    continue;
                }
                float fade = 1f - shot.Age / ShotSeconds;
                Vector3 scale = shot.Tracer.localScale;
                shot.Tracer.localScale = new Vector3(0.07f * fade, scale.y, 0.07f * fade);
                shot.Flash.localScale = Vector3.one * Mathf.Max(0.001f, 0.3f * fade);
                for (int index = 0; index < shot.Sparks.Count; index++)
                {
                    float angle = index * GS.TAU / 4f + 0.4f;
                    ModelKit.SetPosition(shot.Sparks[index], shot.Endpoint + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0.4f) * shot.Age * 5f);
                    shot.Sparks[index].localScale = Vector3.one * Mathf.Max(0.001f, 0.15f * fade);
                }
            }
            foreach (Wreck wreck in _wrecks)
            {
                if (!wreck.Active)
                {
                    continue;
                }
                wreck.Age += step;
                float age = wreck.Age;
                if (age >= WreckSeconds)
                {
                    wreck.Active = false;
                    wreck.Root.gameObject.SetActive(false);
                    continue;
                }
                Vector3 start = wreck.Origin;
                wreck.Root.position = GS.U(start + wreck.Direction * age * 3f + Vector3.down * Mathf.Min(Mathf.Max(0f, start.y - 0.3f), age * age * 5f));
                ModelKit.SetEuler(wreck.Plane, new Vector3(age * 0.65f, wreck.Yaw + age * 0.25f, age * 1.9f));
                float shrink = Mathf.Clamp((WreckSeconds - age) / 0.35f, 0.001f, 1f);
                wreck.Plane.localScale = Vector3.one * shrink;
                ModelKit.SetVisible(wreck.Burst, age < 0.4f);
                wreck.Burst.localScale = Vector3.one * Mathf.Max(0.001f, (0.4f - age) * 4.5f);
                for (int index = 0; index < wreck.Smoke.Count; index++)
                {
                    float phase = Mathf.Repeat(age * 0.7f + index / 4f, 1f);
                    ModelKit.SetPosition(wreck.Smoke[index], new Vector3(Mathf.Sin(index * 2.4f) * phase, 0.8f + phase * 3.3f, phase * 1.1f));
                    wreck.Smoke[index].localScale = Vector3.one * (0.35f + phase * 1.2f) * shrink;
                }
            }
        }

        static bool Valid(Vector3 value)
        {
            return GS.Finite(value) && Mathf.Abs(value.x) < 2000f && Mathf.Abs(value.y) < 2000f && Mathf.Abs(value.z) < 2000f;
        }
    }
}
