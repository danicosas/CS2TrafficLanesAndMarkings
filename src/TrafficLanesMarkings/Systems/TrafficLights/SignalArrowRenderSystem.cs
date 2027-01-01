using System;
using System.IO;
using Colossal.Logging;
using Game;
using Game.Common;
using Game.Rendering;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Prefabs;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Draws the arrows on the traffic lights (<see cref="SignalArrow"/>): in front of each lamp for
    /// vehicles a flat black disc with an arrow cut out of it, through which the game's own lamp
    /// shines while it is lit. The method of the mod Write Everywhere: one flat mesh, drawn with
    /// Graphics.DrawMesh every frame at the place of the object and a material on the game's own
    /// shader. No prefab, and nothing in the city.
    ///
    /// What is drawn: the lamps inside the camera's view, seen from the front, of the lights that are
    /// near enough for the game to draw them (CullingInfo.m_PassedCulling, set by PreCullingSystem,
    /// which does not look at the edges of the screen), and larger on the screen than
    /// <see cref="kSmallestLampPx"/>: from farther away an arrow is a dot like the round lamp. On a
    /// screen of 1080 lines with a view of 60 degrees that is at 80 to 95 m for the lamps on a post and
    /// at 100 to 115 m for the larger ones at the end of an arm, on a 4K screen at twice that.
    ///
    /// Cost: a Burst job that looks once at every light with an arrow in the city, and one DrawMesh per
    /// lamp, 3 for a light on a post and 6 for one with an arm. A junction with eight lights with arms
    /// has 48, about half of them with their back to the camera, which are left out. The masks throw no
    /// shadow, or each would be drawn again for every shadow map.
    ///
    /// Rendering, after the game has moved the camera and worked out what is near enough. Idle while no
    /// light has an arrow, and with the option off (SignalArrowSystem takes them away).
    /// </summary>
    public partial class SignalArrowRenderSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private const string kShader = "BH/SG_DefaultShader";
        // A lamp that is this many pixels wide shows no arrow any more.
        private const float kSmallestLampPx = 3f;
        // How much of the picture's width the disc fills (LENS_DISC in tools/make-line-pictures.py).
        private const float kDiscPart = 126f / 128f;
        // The picture is cut out where it is less opaque than this. The game's shader knows only drawn
        // or not, and from afar it reads the picture blurred until the whole disc is one shade: about
        // two thirds opaque, less than this. So a far-off mask goes away; with less than that it would
        // close over the lamp, and the light would look switched off.
        private const float kCutoff = 0.7f;

        private struct Mask
        {
            public float4x4 matrix;
            public SignalArrowShape shape;
        }

        private CameraUpdateSystem _cameras;
        private EntityQuery _arrowQuery;
        private ComponentTypeHandle<SignalArrow> _arrowType;
        private ComponentTypeHandle<Transform> _transformType;
        private ComponentTypeHandle<CullingInfo> _cullingInfoType;
        private NativeArray<SignalLens> _lenses;
        private NativeList<Mask> _masks;
        // The six sides of the camera's view: the direction into the view, and the distance.
        private readonly Plane[] _viewSides = new Plane[6];
        private NativeArray<float4> _planes;

        // Made when the first arrow comes into view. By shape; none for SignalArrowShape.None.
        private Mesh _quad;
        private Material[] _materials;

        protected override void OnCreate()
        {
            base.OnCreate();
            _cameras = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            // Hidden: a tool shows its preview in place of the light.
            _arrowQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SignalArrow>(), ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<CullingInfo>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Hidden>() },
            });
            _arrowType = GetComponentTypeHandle<SignalArrow>(isReadOnly: true);
            _transformType = GetComponentTypeHandle<Transform>(isReadOnly: true);
            _cullingInfoType = GetComponentTypeHandle<CullingInfo>(isReadOnly: true);
            _lenses = new NativeArray<SignalLens>(SignalLenses.All, Allocator.Persistent);
            _masks = new NativeList<Mask>(Allocator.Persistent);
            _planes = new NativeArray<float4>(_viewSides.Length, Allocator.Persistent);
            RequireForUpdate(_arrowQuery);
        }

        protected override void OnDestroy()
        {
            _lenses.Dispose();
            _masks.Dispose();
            _planes.Dispose();
            if (_materials != null)
            {
                foreach (var material in _materials)
                {
                    if (material == null) continue;
                    UnityEngine.Object.Destroy(material.GetTexture("_BaseColorMap"));
                    UnityEngine.Object.Destroy(material);
                }
                UnityEngine.Object.Destroy(_quad);
            }
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!_cameras.TryGetLODParameters(out LODParameters view)) return;
            // As the game's LightCullingSystem does for its lamps.
            GeometryUtility.CalculateFrustumPlanes(_cameras.activeCamera, _viewSides);
            for (int i = 0; i < _viewSides.Length; i++) _planes[i] = new float4(_viewSides[i].normal, _viewSides[i].distance);
            _arrowType.Update(this);
            _transformType.Update(this);
            _cullingInfoType.Update(this);
            _masks.Clear();
            JobChunkExtensions.Schedule(new FindMasksJob
            {
                m_ArrowType = _arrowType,
                m_TransformType = _transformType,
                m_CullingInfoType = _cullingInfoType,
                m_Lenses = _lenses,
                m_Planes = _planes,
                m_CameraPosition = view.cameraPosition,
                m_Reach = view.cameraPixelHeight / (math.tan(math.radians(view.fieldOfView * 0.5f)) * kSmallestLampPx),
                m_Masks = _masks,
            }, _arrowQuery, Dependency).Complete();
            if (_masks.Length == 0) return;
            if (_materials == null && !MakeMaterials())
            {
                Enabled = false;
                return;
            }
            for (int i = 0; i < _masks.Length; i++)
            {
                Mask mask = _masks[i];
                Graphics.DrawMesh(_quad, mask.matrix, _materials[(int)mask.shape], 0, null, 0, null, ShadowCastingMode.Off, true, null, LightProbeUsage.BlendProbes);
            }
        }

        [BurstCompile]
        private struct FindMasksJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<SignalArrow> m_ArrowType;
            [ReadOnly] public ComponentTypeHandle<Transform> m_TransformType;
            [ReadOnly] public ComponentTypeHandle<CullingInfo> m_CullingInfoType;
            [ReadOnly] public NativeArray<SignalLens> m_Lenses;
            [ReadOnly] public NativeArray<float4> m_Planes;
            public float3 m_CameraPosition;
            /// <summary>How far a lamp is drawn, in metres per metre of its radius.</summary>
            public float m_Reach;
            public NativeList<Mask> m_Masks;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<SignalArrow> arrows = chunk.GetNativeArray(ref m_ArrowType);
                NativeArray<Transform> transforms = chunk.GetNativeArray(ref m_TransformType);
                NativeArray<CullingInfo> cullingInfos = chunk.GetNativeArray(ref m_CullingInfoType);
                for (int i = 0; i < arrows.Length; i++)
                {
                    if (cullingInfos[i].m_PassedCulling == 0) continue;
                    Transform transform = transforms[i];
                    float3 toCamera = m_CameraPosition - transform.m_Position;
                    // From behind only the housing is seen.
                    if (math.dot(math.forward(transform.m_Rotation), toCamera) <= 0f) continue;
                    float distance = math.length(toCamera);
                    SignalArrow arrow = arrows[i];
                    for (int l = arrow.firstLens; l < arrow.firstLens + arrow.lensCount; l++)
                    {
                        SignalLens lens = m_Lenses[l];
                        if (distance > lens.radius * m_Reach) continue;
                        float3 position = transform.m_Position + math.rotate(transform.m_Rotation, lens.centre);
                        if (!IsInView(position, lens.radius)) continue;
                        float width = lens.radius * 2f / kDiscPart;
                        m_Masks.Add(new Mask
                        {
                            matrix = float4x4.TRS(position, transform.m_Rotation, new float3(width, width, 1f)),
                            shape = arrow.shape,
                        });
                    }
                }
            }

            private bool IsInView(float3 centre, float radius)
            {
                for (int i = 0; i < m_Planes.Length; i++)
                {
                    if (math.dot(m_Planes[i].xyz, centre) + m_Planes[i].w < -radius) return false;
                }
                return true;
            }
        }

        /// <summary>False, with an error in the log, when it cannot be done.</summary>
        private bool MakeMaterials()
        {
            var shader = Shader.Find(kShader);
            if (shader == null)
            {
                log.Error($"SignalArrowRenderSystem: the game has no shader '{kShader}', the traffic lights show no arrows");
                return false;
            }
            if (!PictureAssets.TryOpen(out _, out string folder)) return false;
            var shapes = (SignalArrowShape[])Enum.GetValues(typeof(SignalArrowShape));
            var materials = new Material[shapes.Length];
            foreach (var shape in shapes)
            {
                if (shape == SignalArrowShape.None) continue;
                var picture = PictureAssets.LoadPicture(Path.Combine(folder, $"Lens{shape}.png"));
                if (picture == null) return false;
                materials[(int)shape] = MakeMaterial(shader, picture);
            }
            _quad = MakeQuad();
            _materials = materials;
            return true;
        }

        private static Material MakeMaterial(Shader shader, Texture2D picture)
        {
            var material = new Material(shader) { name = picture.name, enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            material.SetTexture("_BaseColorMap", picture);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 0f);
            material.SetFloat("_AlphaCutoffEnable", 1f);
            material.SetFloat("_AlphaCutoff", kCutoff);
            // No paint on the ground reaches it.
            material.SetFloat("colossal_DecalLayerMask", math.asfloat((int)DecalLayers.Vehicles));
            HDMaterial.ValidateMaterial(material);
            return material;
        }

        /// <summary>One metre wide, seen from the side z points to: there x points to the left.</summary>
        private static Mesh MakeQuad()
        {
            var mesh = new Mesh { name = "TrafficLanesMarkings Signal Arrow", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = new[] { new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f), new Vector2(0f, 0f) };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
