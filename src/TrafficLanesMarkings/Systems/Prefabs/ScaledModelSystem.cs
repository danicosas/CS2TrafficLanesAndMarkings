using System;
using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game;
using Game.Prefabs;
using Game.Rendering;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// Copies of object prefabs for the objects of drawn lines that are not put up as their model is:
    /// in another size, as a part of a decal, as a worn decal, or because the model does something in the
    /// game that a prop along a line must not do. One for each model and look, made when the first object
    /// needs it and kept until the game closes.
    ///
    /// The game draws an object in its own size with one exception: a tree, which it scales by its
    /// stage of growth and the sizes its model has in each stage (BatchDataHelpers.
    /// CalculateTreeSubMeshData, used for everything that is a Plant and a Tree). So the copy gets
    /// sizes of growth, and an object of it is a tree, a grown-up one that has just become that
    /// (<see cref="SetSize"/>): the game then draws it exactly as large as the copy says. What the
    /// game knows about the size of the model goes along: bounds for the camera, from how far away it is
    /// drawn, where it collides, where its lights are, and the objects that stand on it, which are copies
    /// of that size themselves.
    ///
    /// A model with a job in the game (<see cref="kJobs"/>) is copied without it. Its objects are neither
    /// saved nor do they outlast a change of the road, so a line, a resident or a vehicle that had one as
    /// its stop, place or parking space would lose it; they only stand there. The same for what it
    /// brings along that belongs to such a job: lanes, areas and networks.
    ///
    /// Only adds prefabs, and none that could be found in a menu or be picked by the game for another
    /// object. Nothing in a saved city has one: the objects of lines are not saved
    /// (<see cref="LineObject"/>). Runs in PrefabUpdate, before the game's systems that set up a new
    /// prefab, like <see cref="LineLookSystem"/>.
    /// </summary>
    public partial class ScaledModelSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // A city that loads with many sizes gets them over some frames, and worn decals, whose picture
        // takes a moment to draw, one in each.
        private const int kPerFrame = 20;

        // The parts of a prefab that give its objects something to do. DoesMore looks for the data they
        // give the prefab.
        private static readonly Type[] kJobs =
        {
            typeof(TransportStop), typeof(WorkStop), typeof(MailBox), typeof(ParkingSpace), typeof(UtilityObject), typeof(TrafficLightObject),
            typeof(SpawnLocation), typeof(ActivityLocation), typeof(PillarObject), typeof(OutsideConnection), typeof(MoveableBridge),
            typeof(ObjectSubNets), typeof(ObjectSubAreas), typeof(ObjectSubLanes),
        };

        private sealed class Copy
        {
            /// <summary>Entity.Null for one that could not be made.</summary>
            public Entity prefab;
            public bool finished;
            public bool finishing;
        }

        private PrefabSystem _prefabSystem;
        // By the model, its size in thousandths, and of a decal the part of it in hundredths, across and
        // along, and its wear (LineLooks.WearOf).
        private readonly Dictionary<(Entity, int3, int2, MarkingLineLook), Copy> _copies = new Dictionary<(Entity, int3, int2, MarkingLineLook), Copy>();
        private readonly List<(Entity model, int3 size, int2 part, MarkingLineLook wear)> _wanted = new List<(Entity, int3, int2, MarkingLineLook)>();
        // By the mesh, how much further away it is drawn, in halves of the game's bias, the part and the
        // wear as above, and of a worn one the size of the whole decal in millimetres.
        private readonly Dictionary<(RenderPrefab, int, int2, MarkingLineLook, int2), RenderPrefab> _meshes = new Dictionary<(RenderPrefab, int, int2, MarkingLineLook, int2), RenderPrefab>();
        private readonly Dictionary<Entity, bool> _doesMore = new Dictionary<Entity, bool>();
        private bool _drewPicture;

        /// <summary>Whether there is a copy at all.</summary>
        public bool HasCopies => _copies.Count > 0;

        /// <summary>The prefab for objects of <paramref name="model"/> that are
        /// <paramref name="scale"/> times as large. False while it is not there yet: it is made in the
        /// next frames. The model itself when it can be put up as it is or no copy could be made, and
        /// Entity.Null when only a copy would do and there is none.</summary>
        public bool TryGet(Entity model, float3 scale, out Entity prefab) => TryGet(model, scale, 1f, default, out prefab);

        /// <param name="part">Of a decal: how much of its picture it shows, across and along, from its
        /// left and near end. 1 for all.</param>
        /// <param name="wear">Of a decal: from LineLooks.WearOf.</param>
        public bool TryGet(Entity model, float3 scale, float2 part, MarkingLineLook wear, out Entity prefab)
        {
            prefab = model;
            var size = math.max((int3)math.round(scale * 1000f), 1);
            var share = math.clamp((int2)math.round(part * 100f), 1, 100);
            bool doesMore = DoesMore(model);
            if (!doesMore && math.all(size == 1000) && math.all(share == 100) && wear.IsDefault) return true;
            var key = (model, size, share, wear);
            if (!_copies.TryGetValue(key, out Copy copy))
            {
                if (!_wanted.Contains(key)) _wanted.Add(key);
                return false;
            }
            if (copy.prefab == Entity.Null)
            {
                if (doesMore) prefab = Entity.Null;
                return true;
            }
            // One that is being finished already stands on itself.
            if (!copy.finished && !copy.finishing)
            {
                copy.finishing = true;
                copy.finished = Finish(model, copy.prefab, (float3)size * 0.001f);
                copy.finishing = false;
                if (!copy.finished) return false;
            }
            prefab = copy.prefab;
            return true;
        }

        /// <summary>Makes a new object as large as its prefab says. False when that is an ordinary one,
        /// whose objects have their own size.</summary>
        public static bool SetSize(EntityManager em, Entity made, Entity prefab)
        {
            float3 scale = em.HasComponent<ScaledModel>(prefab) ? em.GetComponentData<ScaledModel>(prefab).scale : 1f;
            if (em.HasComponent<Game.Objects.Stack>(made) && em.HasComponent<StackData>(prefab))
                em.SetComponentData(made, new Game.Objects.Stack { m_Range = StackRange(em.GetComponentData<StackData>(prefab), scale) });
            if (math.all(scale == 1f)) return false;
            var tree = new Game.Objects.Tree { m_State = Game.Objects.TreeState.Adult, m_Growth = 0 };
            if (em.HasComponent<Game.Objects.Tree>(made)) em.SetComponentData(made, tree);
            else em.AddComponentData(made, tree);
            if (!em.HasComponent<Game.Objects.Plant>(made)) em.AddComponentData(made, default(Game.Objects.Plant));
            return true;
        }

        /// <summary>From where to where an object reaches that the game puts together from pieces, a pole
        /// for example: as the game has it for one that stands by itself (SubObjectSystem). The game
        /// fits the pieces to it, whatever their size.</summary>
        private static Bounds1 StackRange(StackData pieces, float3 scale)
        {
            float along = pieces.m_Direction == StackDirection.Right ? scale.x : pieces.m_Direction == StackDirection.Up ? scale.y : scale.z;
            float end = pieces.m_Direction == StackDirection.Up
                ? pieces.m_LastBounds.max
                : pieces.m_FirstBounds.max + MathUtils.Size(pieces.m_MiddleBounds) * 2f + MathUtils.Size(pieces.m_LastBounds);
            return new Bounds1(pieces.m_FirstBounds.min * along, end * along);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
        }

        protected override void OnUpdate()
        {
            if (_wanted.Count == 0) return;
            _drewPicture = false;
            int count = 0;
            while (count < _wanted.Count && count < kPerFrame && !_drewPicture)
            {
                var wanted = _wanted[count++];
                var copy = new Copy();
                try { copy.prefab = Make(wanted.model, wanted.size, wanted.part, wanted.wear); }
                catch (Exception e) { log.Error(e, $"ScaledModelSystem: no copy of model #{wanted.model.Index}"); }
                _copies[wanted] = copy;
            }
            _wanted.RemoveRange(0, count);
        }

        // ----- models with a job --------------------------------------------------------

        /// <summary>Whether a model, or one of those that stand on it, does more in the game than stand
        /// there.</summary>
        private bool DoesMore(Entity model)
        {
            if (_doesMore.TryGetValue(model, out bool known)) return known;
            // For a model that stands on itself.
            _doesMore[model] = false;
            bool more = EntityManager.HasComponent<TransportStopData>(model) || EntityManager.HasComponent<UtilityObjectData>(model)
                || EntityManager.HasComponent<TrafficLightData>(model) || EntityManager.HasComponent<SpawnLocationData>(model)
                || EntityManager.HasComponent<PillarData>(model) || EntityManager.HasComponent<OutsideConnectionData>(model)
                || EntityManager.HasComponent<MoveableBridgeData>(model)
                || EntityManager.HasBuffer<SubNet>(model) || EntityManager.HasBuffer<SubArea>(model) || EntityManager.HasBuffer<SubLane>(model);
            if (!more && EntityManager.HasBuffer<SubObject>(model))
            {
                var parts = EntityManager.GetBuffer<SubObject>(model, isReadOnly: true);
                for (int i = 0; i < parts.Length && !more; i++) more = DoesMore(parts[i].m_Prefab);
            }
            if (!more && EntityManager.HasBuffer<PlaceholderObjectElement>(model))
            {
                var variants = EntityManager.GetBuffer<PlaceholderObjectElement>(model, isReadOnly: true);
                for (int i = 0; i < variants.Length && !more; i++) more = DoesMore(variants[i].m_Object);
            }
            _doesMore[model] = more;
            return more;
        }

        private bool IsMarker(Entity model)
            => !EntityManager.HasComponent<ObjectGeometryData>(model)
               || (EntityManager.GetComponentData<ObjectGeometryData>(model).m_Flags & Game.Objects.GeometryFlags.Marker) != 0;

        // ----- making a copy --------------------------------------------------------------

        private Entity Make(Entity model, int3 size, int2 part, MarkingLineLook wear)
        {
            if (!_prefabSystem.TryGetPrefab(model, out PrefabBase source) || source == null) return Entity.Null;
            PrefabBase copy = source.Clone($"TrafficLanesMarkings {source.name} {size.x}/{size.y}/{size.z} {_copies.Count + 1}");
            // Its old names, its places in the menus and among the models the game picks from, and that
            // it can be locked.
            copy.Remove<ObsoleteIdentifiers>();
            copy.Remove<UIObject>();
            copy.Remove<UIAdditionalGroups>();
            copy.Remove<SpawnableObject>();
            copy.Remove<Unlockable>();
            copy.Remove<ManualUnlockable>();
            foreach (Type job in kJobs) copy.Remove(job);
            float3 scale = (float3)size * 0.001f;
            if (copy is ObjectGeometryPrefab shape && shape.m_Meshes != null)
                foreach (ObjectMeshInfo piece in shape.m_Meshes)
                    if (piece.m_Mesh is RenderPrefab mesh && mesh != null) piece.m_Mesh = MeshOf(mesh, scale, part, wear);
            if (!_prefabSystem.AddPrefab(copy) || !_prefabSystem.TryGetEntity(copy, out Entity prefab)) return Entity.Null;
            EntityManager.AddComponentData(prefab, new ScaledModel { scale = scale });
            log.Debug($"ScaledModelSystem: made '{copy.name}'");
            return prefab;
        }

        /// <summary>The mesh for a copy: the model's own, or a copy of that with the same shape. The game
        /// takes from the size of the mesh from how far away it is drawn, which has to be that of the
        /// larger or smaller object; and which part of its picture a decal shows, and the picture itself,
        /// belong to the mesh.</summary>
        private RenderPrefab MeshOf(RenderPrefab source, float3 scale, int2 part, MarkingLineLook wear)
        {
            if (!source.Has<DecalProperties>())
            {
                part = 100;
                wear = default;
            }
            float3 own = MathUtils.Size(source.bounds);
            float2 share = (float2)part * 0.01f;
            // A part of a decal goes out of sight with the whole ones beside it.
            float3 whole = own * scale / new float3(share.x, 1f, share.y);
            float larger = math.max(RenderingUtils.GetRenderingSize(whole), 1e-4f) / math.max(RenderingUtils.GetRenderingSize(own), 1e-4f);
            // Twice as large is drawn twice as far away with a bias that is 1 lower (RenderingUtils.
            // CalculateLodLimit). In halves, or a range of sizes would be as many meshes.
            int halves = (int)math.round(-2f * math.log2(larger));
            bool otherPicture = math.any(part != 100) || !wear.IsDefault;
            if (halves == 0 && !otherPicture) return source;
            var key = (source, halves, part, wear, wear.IsDefault ? default(int2) : (int2)math.round(whole.xz * 1000f));
            if (_meshes.TryGetValue(key, out RenderPrefab known)) return known;

            var mesh = (RenderPrefab)source.Clone($"TrafficLanesMarkings {source.name} {_meshes.Count + 1}");
            mesh.Remove<ObsoleteIdentifiers>();
            SetDistance(mesh, math.cmax(own), halves * 0.5f);
            if (otherPicture)
            {
                // Its simpler meshes for the distance would show the old picture.
                mesh.GetComponent<LodProperties>().m_LodMeshes = Array.Empty<RenderPrefab>();
                var decal = mesh.GetComponent<DecalProperties>();
                if (!wear.IsDefault && PictureAssets.TryOpen(out var database, out _))
                {
                    _drewPicture = true;
                    try { WornDecals.Apply(database, mesh, decal, wear, whole.xz); }
                    catch (Exception e) { log.Error(e, $"ScaledModelSystem: '{source.name}' is drawn without wear, its picture could not be read"); }
                }
                // From its left and near end, as the game lays the picture on a decal (SymbolPictures).
                Bounds2 area = decal.m_TextureArea;
                decal.m_TextureArea = new Bounds2(area.min, area.min + (area.max - area.min) * share);
            }
            _prefabSystem.AddPrefab(mesh);
            _meshes[key] = mesh;
            return mesh;
        }

        /// <summary>Adds to the two values that say from how far away a mesh and its shadow are
        /// drawn. A mesh without values of its own has those the game works out for it
        /// (MeshSystem).</summary>
        private static void SetDistance(RenderPrefab mesh, float longestM, float bias)
        {
            if (!mesh.TryGet(out LodProperties distance))
            {
                distance = mesh.AddComponent<LodProperties>();
                distance.m_LodMeshes = Array.Empty<RenderPrefab>();
                distance.m_Bias = longestM > 0f && longestM <= 5f ? 1.2f * math.pow(longestM / 5f, 3f) : 0f;
                // On top of the other one and the game's half.
                distance.m_ShadowBias = math.max(1.5f * distance.m_Bias, 0.5f) - 0.5f - distance.m_Bias;
            }
            distance.m_Bias += bias;
        }

        // ----- once the game has set it up ------------------------------------------------

        /// <summary>False while the game has not set the copy up, or a copy for what stands on it is
        /// missing.</summary>
        private bool Finish(Entity model, Entity prefab, float3 scale)
        {
            if (!EntityManager.GetComponentData<ObjectData>(prefab).m_Archetype.Valid) return false;
            if (!TakeParts(prefab, scale) || !TakeVariants(model, prefab, scale)) return false;
            if (!math.all(scale == 1f) && EntityManager.HasComponent<ObjectGeometryData>(prefab)) Resize(prefab, scale);
            return true;
        }

        /// <summary>A copy of something that stands on another object. An animal or a vehicle stays as it
        /// is.</summary>
        private bool TryGetPart(Entity part, float3 scale, out Entity prefab)
        {
            if (EntityManager.HasComponent<StaticObjectData>(part)) return TryGet(part, scale, out prefab);
            prefab = part;
            return true;
        }

        /// <summary>What stands on the objects of the copy: copies too, so that a table has chairs of its
        /// own size. Markers of a job, a place to sit for example, are left out.</summary>
        private bool TakeParts(Entity prefab, float3 scale)
        {
            if (!EntityManager.HasBuffer<SubObject>(prefab)) return true;
            using var parts = EntityManager.GetBuffer<SubObject>(prefab, isReadOnly: true).ToNativeArray(Allocator.Temp);
            var copies = new Entity[parts.Length];
            bool ready = true;
            for (int i = 0; i < parts.Length; i++)
            {
                Entity part = parts[i].m_Prefab;
                if (part == Entity.Null || (DoesMore(part) && IsMarker(part))) continue;
                ready &= TryGetPart(part, scale, out copies[i]);
            }
            if (!ready) return false;
            var taken = EntityManager.GetBuffer<SubObject>(prefab);
            taken.Clear();
            for (int i = 0; i < parts.Length; i++)
            {
                if (copies[i] == Entity.Null) continue;
                SubObject part = parts[i];
                part.m_Prefab = copies[i];
                part.m_Position *= scale;
                taken.Add(part);
            }
            return true;
        }

        /// <summary>The copy of a stand-in, which the game replaces with one of several models, has copies
        /// of those, as likely as they are.</summary>
        private bool TakeVariants(Entity model, Entity prefab, float3 scale)
        {
            if (!EntityManager.HasBuffer<PlaceholderObjectElement>(prefab) || !EntityManager.HasBuffer<PlaceholderObjectElement>(model)) return true;
            using var variants = EntityManager.GetBuffer<PlaceholderObjectElement>(model, isReadOnly: true).ToNativeArray(Allocator.Temp);
            var copies = new Entity[variants.Length];
            bool ready = true;
            for (int i = 0; i < variants.Length; i++) ready &= TryGetPart(variants[i].m_Object, scale, out copies[i]);
            if (!ready) return false;
            for (int i = 0; i < variants.Length; i++)
                if (copies[i] != Entity.Null && !EntityManager.HasComponent<SpawnableObjectData>(copies[i]) && EntityManager.HasComponent<SpawnableObjectData>(variants[i].m_Object))
                    EntityManager.AddComponentData(copies[i], EntityManager.GetComponentData<SpawnableObjectData>(variants[i].m_Object));
            var taken = EntityManager.GetBuffer<PlaceholderObjectElement>(prefab);
            taken.Clear();
            for (int i = 0; i < copies.Length; i++)
                if (copies[i] != Entity.Null) taken.Add(new PlaceholderObjectElement(copies[i]));
            return true;
        }

        private void Resize(Entity prefab, float3 scale)
        {
            // A grown-up tree that has just become that is drawn in the size of a young one, as the root
            // of their proportion.
            var growth = new GrowthScaleData { m_ChildSize = scale * scale, m_TeenSize = scale * scale, m_AdultSize = 1f, m_ElderlySize = 1f, m_DeadSize = 1f };
            if (EntityManager.HasComponent<GrowthScaleData>(prefab)) EntityManager.SetComponentData(prefab, growth);
            else EntityManager.AddComponentData(prefab, growth);

            var geometry = EntityManager.GetComponentData<ObjectGeometryData>(prefab);
            geometry.m_Bounds.min *= scale;
            geometry.m_Bounds.max *= scale;
            geometry.m_Size *= scale;
            geometry.m_Pivot *= scale;
            geometry.m_LegSize *= scale;
            geometry.m_LegOffset *= scale.xz;
            EntityManager.SetComponentData(prefab, geometry);

            if (EntityManager.HasBuffer<SubMesh>(prefab))
            {
                var meshes = EntityManager.GetBuffer<SubMesh>(prefab);
                for (int i = 0; i < meshes.Length; i++)
                {
                    SubMesh mesh = meshes[i];
                    mesh.m_Position *= scale;
                    meshes[i] = mesh;
                }
            }
            if (!EntityManager.HasBuffer<Effect>(prefab)) return;
            var effects = EntityManager.GetBuffer<Effect>(prefab);
            for (int i = 0; i < effects.Length; i++)
            {
                Effect effect = effects[i];
                effect.m_Position *= scale;
                effects[i] = effect;
            }
        }
    }
}
