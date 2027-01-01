using System.IO;
using Colossal.IO.AssetDatabase;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.Rendering;
using UnityEngine;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using Surface = Colossal.AssetPipeline.Surface;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The mesh a line style is painted with when it has a colour, a width or settings of its own
    /// (<see cref="LineLookSystem"/>), and the mesh of the styles of which there is no other
    /// (<see cref="LineMeshSystem"/>): a picture drawn here and now (<see cref="LinePicture"/>) on the
    /// kind of mesh <see cref="DecalMeshBuilder"/> makes of the pictures that ship with the mod. The
    /// pavement is a raised strip instead. Main thread only.
    /// </summary>
    internal static class LineLookMesh
    {
        // How far a raised strip reaches into the road, so that no gap shows under it.
        private const float kStripFootM = 0.25f;
        // The shortest tile the game repeats at its true length (BatchDataHelpers.GetTileCount). It
        // fits a whole number of them to a line, so a shorter tile leaves fewer lines without any.
        private const float kStripTileM = 1f;
        // Never quite level with the road, or the two would flicker through each other.
        private const float kLowestStripM = 0.01f;

        /// <param name="name">Name of the render prefab, unique in the game.</param>
        public static RenderPrefab Build(ILocalAssetDatabase database, string name, MarkingStyle style, MarkingLineLook look)
        {
            LinePattern pattern = LineLooks.PatternOf((int)style);
            look = LineLooks.Complete((int)style, look);
            var picture = new LinePicture(pattern, look);
            if (pattern == LinePattern.Pavement) return BuildStrip(database, name, picture, look);

            string file = TemporaryFile(name);
            try
            {
                picture.Save(file);
                bool isCurb = pattern == LinePattern.Curb;
                return DecalMeshBuilder.Build(database, "", new DecalRecipe
                {
                    name = name,
                    picture = file,
                    template = "CurvedDecal",
                    // As tall as the boxes of the game's lines.
                    size = new Vector3(picture.size.x, 1f, picture.size.y),
                    // Shine, order and relief as LineMeshSystem has them for lines and for the curb.
                    smoothness = isCurb ? 0.05f : 0.4f,
                    drawOrder = isCurb ? 112 : 3,
                    // On bridges too, whose decks count as buildings, as the game's lines.
                    layers = DecalLayers.Terrain | DecalLayers.Roads | DecalLayers.Buildings,
                    coversRelief = isCurb,
                    patterns = picture.patterns,
                    endOverlap = pattern is LinePattern.Solid or LinePattern.DoubleSolid ? 0.1f : 0f,
                });
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>A raised strip, repeated along the line like the meshes of the game's fences and
        /// bent by the same material.</summary>
        private static RenderPrefab BuildStrip(ILocalAssetDatabase database, string name, LinePicture picture, MarkingLineLook look)
        {
            float width = look.Get(LineSetting.Width) * 0.001f;
            float height = Mathf.Max(kLowestStripM, look.Get(LineSetting.Height) * 0.001f);
            string file = TemporaryFile(name), maskFile = TemporaryFile(name + " Mask");
            TextureAsset texture, mask;
            try
            {
                picture.Save(file);
                // No metal, no coat, a quarter of the shine.
                new LinePicture(0, 0, 0, 64).Save(maskFile);
                texture = PictureAssets.ImportTexture(database, name, file);
                mask = PictureAssets.ImportTexture(database, name + " Mask", maskFile);
            }
            finally
            {
                File.Delete(file);
                File.Delete(maskFile);
            }

            SurfaceAsset surface;
            using (var material = new Surface(name, "Curved"))
            {
                material.AddProperty("_Metallic", 0f);
                material.AddProperty("_Smoothness", 1f);
                surface = database.AddAsset<SurfaceAsset, Surface>(AssetDataPath.Create(name), material);
                surface.UpdateTexture("_BaseColorMap", texture);
                surface.UpdateTexture("_MaskMap", mask);
                surface.Save(force: false, saveTextures: false, vt: false);
                surface.Unload();
            }

            var size = new Vector3(width, height + kStripFootM, kStripTileM);
            var centre = new Vector3(0f, 0.5f * (height - kStripFootM), 0f);
            Mesh box = DecalMeshBuilder.CreateBox(size, centre, LinePicture.kPavementTileM);
            int indexCount = box.triangles.Length;

            var prefab = ScriptableObject.CreateInstance<RenderPrefab>();
            prefab.name = name;
            prefab.geometryAsset = DecalMeshBuilder.SaveGeometry(database, name, box, out int vertexCount);
            prefab.surfaceAssets = new[] { surface };
            prefab.bounds = new Bounds3(centre - size * 0.5f, centre + size * 0.5f);
            prefab.meshCount = 1;
            prefab.vertexCount = vertexCount;
            prefab.indexCount = indexCount;
            var curve = prefab.AddComponent<CurveProperties>();
            curve.m_GeometryTiling = true;
            // Without a count the game divides by zero when a line has more than one tile
            // (BatchDataSystem.UpdateLaneData).
            curve.m_TilingCount = 1;
            return prefab;
        }

        private static string TemporaryFile(string name)
        {
            Directory.CreateDirectory(Application.temporaryCachePath);
            return Path.Combine(Application.temporaryCachePath, name + ".png");
        }
    }
}
