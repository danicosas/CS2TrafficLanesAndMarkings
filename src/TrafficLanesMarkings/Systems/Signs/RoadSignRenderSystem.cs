using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Input;
using Game.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>
    /// Draws the signs <see cref="RoadSignSystem"/> has worked out, with Graphics.DrawMesh and the
    /// game's own shader, as SignalArrowRenderSystem draws the arrows on the lights: no prefab, and
    /// nothing in the city. A sign is two draws, its steel and its painted boards.
    ///
    /// Only what is on the screen is drawn: signs within the view distance of the options, the nearest
    /// <see cref="kMaxSigns"/> of them, inside the camera's view and larger than
    /// <see cref="kSmallestPx"/>. The list of near signs is made when the camera has moved or the signs
    /// have changed. The picture of a sign is painted and its mesh built when it first comes into view,
    /// <see cref="kPaintsPerFrame"/> in a frame; signs that say the same share one picture, and the ones
    /// not seen for longest are dropped.
    ///
    /// Real signs throw back the headlights. In the dark the boards therefore glow with their own
    /// picture, as those of the mod Sign Builder do, from the same hour as its lamps and the game's.
    ///
    /// Rendering, after the game has moved the camera. Idle while there are no signs.
    /// </summary>
    public partial class RoadSignRenderSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private const string kShader = "BH/SG_DefaultShader";
        // As many as Smart Road Signs makes at most.
        private const int kMaxSigns = 700;
        // Every sign that is drawn can have a picture of its own, so none is dropped that is in view.
        private const int kMaxPictures = kMaxSigns;
        private const int kPaintsPerFrame = 2;
        // A sign that is this many pixels large at its longest is not drawn any more.
        private const float kSmallestPx = 8f;
        private const float kRefreshSeconds = 0.5f;
        private const float kRefreshCameraMove = 15f;
        // The part of full daylight below which the signs begin to glow, and where they glow fully.
        private const float kDusk = 0.3f;
        private const float kDark = 0.2f;
        // Of the brightness of a white point of the picture on the screen.
        private const float kGlow = 0.3f;

        private static readonly int s_EmissiveColor = Shader.PropertyToID("_EmissiveColor");

        private sealed class Picture
        {
            public Texture2D texture;
            public Material material;
            public int seen;
        }

        private RoadSignSystem _signs;
        private CameraUpdateSystem _cameras;
        private LightingSystem _lighting;
        private UndergroundViewSystem _underground;
        private SignPainter _painter;

        private readonly List<RoadSign> _near = new List<RoadSign>();
        private readonly List<RoadSign> _all = new List<RoadSign>();
        private readonly Dictionary<ulong, Picture> _pictures = new Dictionary<ulong, Picture>();
        private readonly Plane[] _viewSides = new Plane[6];
        private int _version = -1;
        private float3 _nearCentre;
        private float _nearDistance;
        private float _nextRefresh;
        private float _glow;
        private Material _steel;
        private bool _failed;

        protected override void OnCreate()
        {
            base.OnCreate();
            _signs = World.GetOrCreateSystemManaged<RoadSignSystem>();
            _cameras = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            _lighting = World.GetOrCreateSystemManaged<LightingSystem>();
            _underground = World.GetOrCreateSystemManaged<UndergroundViewSystem>();
            _painter = new SignPainter(_signs.Letters);
        }

        protected override void OnDestroy()
        {
            DropPictures();
            if (_steel != null) Object.Destroy(_steel);
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!_signs.IsOn)
            {
                if (_near.Count > 0 || _pictures.Count > 0)
                {
                    _near.Clear();
                    DropPictures();
                }
                return;
            }
            if (_failed || _underground.undergroundOn || !_cameras.TryGetLODParameters(out LODParameters view)) return;
            RefreshNear(view.cameraPosition);
            if (_near.Count == 0) return;
            if (_steel == null && !MakeSteel()) return;
            RefreshGlow();
            GeometryUtility.CalculateFrustumPlanes(_cameras.activeCamera, _viewSides);
            // Metres at which something one metre large is as small as is still drawn.
            float reach = view.cameraPixelHeight / (2f * math.tan(math.radians(view.fieldOfView * 0.5f)) * kSmallestPx);
            int paints = kPaintsPerFrame;
            for (int i = 0; i < _near.Count; i++)
            {
                RoadSign sign = _near[i];
                if (sign.hidden || math.distance(sign.position, view.cameraPosition) > sign.size * reach
                    || !GeometryUtility.TestPlanesAABB(_viewSides, sign.bounds)) continue;
                if (!_pictures.TryGetValue(sign.faceHash, out Picture picture))
                {
                    if (paints-- <= 0) continue;
                    picture = MakePicture(sign);
                }
                picture.seen = UnityEngine.Time.frameCount;
                if (sign.mesh == null) sign.mesh = SignMesh.Build(sign);
                Matrix4x4 place = float4x4.TRS(sign.position, sign.rotation, 1f);
                ShadowCastingMode shadow = sign.castsShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
                Graphics.DrawMesh(sign.mesh, place, _steel, 0, null, SignMesh.kSteel, null, shadow, true, null, LightProbeUsage.BlendProbes);
                Graphics.DrawMesh(sign.mesh, place, picture.material, 0, null, SignMesh.kFace, null, ShadowCastingMode.Off, true, null, LightProbeUsage.BlendProbes);
            }
        }

        // ----- near signs -------------------------------------------------------------

        private void RefreshNear(float3 camera)
        {
            float distance = Mod.Settings == null ? 0f : Mod.Settings.SignViewDistance;
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool moved = math.distancesq(camera, _nearCentre) > kRefreshCameraMove * kRefreshCameraMove;
            if (_version == _signs.Version && distance == _nearDistance && !(moved && now >= _nextRefresh)) return;
            _version = _signs.Version;
            _nearDistance = distance;
            _nearCentre = camera;
            _nextRefresh = now + kRefreshSeconds;

            for (int i = 0; i < _near.Count; i++) _near[i].near = false;
            _all.Clear();
            _all.AddRange(_near);
            _near.Clear();
            int before = _all.Count;
            _signs.CollectSigns(_all);
            for (int i = before; i < _all.Count; i++)
            {
                _all[i].distanceSq = math.distancesq(_all[i].position, camera);
                if (_all[i].distanceSq <= distance * distance) _near.Add(_all[i]);
            }
            _near.Sort((a, b) => a.distanceSq.CompareTo(b.distanceSq));
            if (_near.Count > kMaxSigns) _near.RemoveRange(kMaxSigns, _near.Count - kMaxSigns);
            for (int i = 0; i < _near.Count; i++) _near[i].near = true;
            // Those that were near before.
            for (int i = 0; i < before; i++)
                if (!_all[i].near) _all[i].DropMesh();
            _all.Clear();
        }

        /// <summary>The sign under the cursor, hidden ones too, or null. Looks at the boards and, for a
        /// sign on a post of its own, at the post.</summary>
        internal RoadSign Pick()
        {
            Camera camera = Camera.main;
            if (camera == null || !_signs.IsOn) return null;
            Ray ray = camera.ScreenPointToRay(InputManager.instance.mousePosition);
            RoadSign best = null;
            float nearest = float.MaxValue;
            for (int i = 0; i < _near.Count; i++)
            {
                if (!TryHit(_near[i], ray.origin, ray.direction, out float distance) || distance >= nearest) continue;
                nearest = distance;
                best = _near[i];
            }
            return best;
        }

        private static bool TryHit(RoadSign sign, float3 origin, float3 direction, out float distance)
        {
            // A small sign far away is easier to point at than it is large.
            const float kLeast = 0.25f;
            const float kPerMetre = 0.01f;
            quaternion back = math.inverse(sign.rotation);
            origin = math.rotate(back, origin - sign.position);
            direction = math.rotate(back, direction);
            float margin = math.max(kLeast, math.length(origin) * kPerMetre);
            distance = float.MaxValue;
            for (int i = 0; i < sign.boards.Count; i++)
            {
                SignBoard board = sign.boards[i];
                float3 front = board.Front;
                float towards = math.dot(direction, front);
                if (math.abs(towards) < 0.001f) continue;
                float at = math.dot(board.corner - origin, front) / towards;
                if (at <= 0f || at >= distance) continue;
                float3 point = origin + direction * at - board.corner;
                float right = math.dot(point, board.right);
                if (right < -margin || right > board.size.x + margin || point.y < -margin || point.y > board.size.y + margin) continue;
                distance = at;
            }
            if (distance < float.MaxValue) return true;
            // The post: where the cursor passes the middle of the sign.
            float2 level = math.normalizesafe(direction.xz);
            float steep = math.dot(direction.xz, level);
            if (steep < 0.001f) return false;
            float along = math.dot(-origin.xz, level) / steep;
            if (along <= 0f) return false;
            float3 near = origin + direction * along;
            if (math.length(near.xz) > margin || near.y < -margin || near.y > sign.size + margin) return false;
            distance = along;
            return true;
        }

        // ----- pictures ---------------------------------------------------------------

        private Picture MakePicture(RoadSign sign)
        {
            if (_pictures.Count >= kMaxPictures) DropOldest();
            Texture2D texture = _painter.Paint(sign.boards);
            Material material = MakeMaterial(texture, Color.white, 0.35f);
            material.SetTexture("_EmissiveColorMap", texture);
            // Its own brightness, whatever the camera's exposure is.
            material.SetFloat("_EmissiveExposureWeight", 0f);
            material.SetFloat("_EmissiveIntensity", 1f);
            material.SetColor(s_EmissiveColor, Color.white * _glow);
            HDMaterial.ValidateMaterial(material);
            var picture = new Picture { texture = texture, material = material };
            _pictures.Add(sign.faceHash, picture);
            return picture;
        }

        private void DropOldest()
        {
            ulong oldest = 0;
            int seen = int.MaxValue;
            foreach (var entry in _pictures)
            {
                if (entry.Value.seen >= seen) continue;
                seen = entry.Value.seen;
                oldest = entry.Key;
            }
            Drop(_pictures[oldest]);
            _pictures.Remove(oldest);
        }

        private void DropPictures()
        {
            foreach (Picture picture in _pictures.Values) Drop(picture);
            _pictures.Clear();
        }

        private static void Drop(Picture picture)
        {
            Object.Destroy(picture.material);
            Object.Destroy(picture.texture);
        }

        private void RefreshGlow()
        {
            float glow = kGlow * math.saturate((kDusk - _lighting.dayLightBrightness) / (kDusk - kDark));
            if (math.abs(glow - _glow) < 0.01f) return;
            _glow = glow;
            foreach (Picture picture in _pictures.Values) picture.material.SetColor(s_EmissiveColor, Color.white * glow);
        }

        private bool MakeSteel()
        {
            if (Shader.Find(kShader) == null)
            {
                log.Error($"RoadSignRenderSystem: the game has no shader '{kShader}', there are no road signs");
                _failed = true;
                return false;
            }
            _steel = MakeMaterial(Texture2D.whiteTexture, new Color(0.42f, 0.43f, 0.43f), 0.45f);
            return true;
        }

        private static Material MakeMaterial(Texture2D picture, Color tint, float smoothness)
        {
            var material = new Material(Shader.Find(kShader)) { name = "TrafficLanesMarkings Sign", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            material.SetTexture("_BaseColorMap", picture);
            material.SetColor("_BaseColor", tint);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", smoothness);
            // No paint on the ground reaches it.
            material.SetFloat("colossal_DecalLayerMask", math.asfloat((int)DecalLayers.Vehicles));
            HDMaterial.ValidateMaterial(material);
            return material;
        }
    }
}
