using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The picture of an installed decal, worn like the paint of a line (<see cref="PaintWear"/>): for
    /// the copy of its mesh that <see cref="ScaledModelSystem"/> makes. The pictures of the decal are
    /// read back from the graphics card, the part of them the decal shows, and saved as pictures of
    /// TLM's own with some of the colour taken away.
    ///
    /// Those of an asset pack are textures. The game's own are virtual textures: one that several
    /// decals share is a file of its own, the others are in one of the material, and the asset database
    /// can turn both into plain textures again. Main thread only.
    /// </summary>
    internal static class WornDecals
    {
        private const string kColours = "_BaseColorMap";
        // The longest side in pixels. Relief and shine are kept uncompressed, so they get less.
        private const int kMostPixels = 2048;
        private const int kMostPixelsOther = 1024;
        // The layers the asset database has room for in each stack of a virtual texture (SurfaceAsset.
        // preProcessedTextureGuids).
        private const int kLayersPerStack = 4;

        // Relief and shine of a decal, which are the same however worn it is.
        private static readonly Dictionary<(SurfaceAsset, string, float4), TextureAsset> s_others = new Dictionary<(SurfaceAsset, string, float4), TextureAsset>();
        // The worn ones, by the decal's material, the part of its pictures it shows, the wear and the size
        // in millimetres.
        private static readonly Dictionary<(SurfaceAsset, float4, MarkingLineLook, int2), SurfaceAsset> s_worn = new Dictionary<(SurfaceAsset, float4, MarkingLineLook, int2), SurfaceAsset>();
        private static int s_count;

        /// <summary>Gives a copy of a decal's mesh pictures of its own. Throws, with the mesh as it was,
        /// when they cannot be read.</summary>
        /// <param name="wear">From LineLooks.WearOf.</param>
        /// <param name="sizeM">Of the whole decal in metres, across and along, so that the wear is as
        /// fine on a large decal as on a small one.</param>
        public static void Apply(ILocalAssetDatabase database, RenderPrefab mesh, DecalProperties decal, MarkingLineLook wear, float2 sizeM)
        {
            Bounds2 area = decal.m_TextureArea;
            var surfaces = new List<SurfaceAsset>();
            foreach (SurfaceAsset source in mesh.surfaceAssets)
            {
                var key = (source, new float4(area.min, area.max), wear, (int2)math.round(sizeM * 1000f));
                if (!s_worn.TryGetValue(key, out SurfaceAsset worn))
                {
                    worn = Copy(database, source, area, new PaintWear(LineLooks.Complete((int)MarkingStyle.Decals, wear), sizeM.y), sizeM);
                    s_worn.Add(key, worn);
                }
                surfaces.Add(worn);
            }
            mesh.surfaceAssets = surfaces;
            // Only that part was read.
            decal.m_TextureArea = new Bounds2(0f, 1f);
        }

        private static SurfaceAsset Copy(ILocalAssetDatabase database, SurfaceAsset source, Bounds2 area, PaintWear paint, float2 sizeM)
        {
            // As the game does when it first draws it, and like the game without unloading them: that
            // would take its place among the virtual textures from it.
            source.LoadProperties(useVT: true);
            string name = $"TrafficLanesMarkings Worn Decal {++s_count}";
            var pictures = new Dictionary<string, TextureAsset>();
            using (var reader = new PictureReader(source, area))
            {
                foreach (KeyValuePair<string, TextureAsset> picture in source.textures)
                {
                    if (picture.Value == null) continue;
                    if (picture.Key == kColours)
                    {
                        Texture2D colours = reader.Read(picture.Key, kMostPixels);
                        Wear(colours, paint, sizeM);
                        pictures[picture.Key] = Save(database, name + picture.Key, colours, compress: true);
                        continue;
                    }
                    var key = (source, picture.Key, new float4(area.min, area.max));
                    if (!s_others.TryGetValue(key, out TextureAsset other))
                    {
                        other = Save(database, name + picture.Key, reader.Read(picture.Key, kMostPixelsOther), compress: false);
                        s_others.Add(key, other);
                    }
                    pictures[picture.Key] = other;
                }
            }

            var surface = database.AddAsset<SurfaceAsset>(AssetDataPath.Create(name));
            surface.CopyFrom(source);
            surface.UpdateTextures(pictures);
            // Written to its file and unloaded, as in DecalMeshBuilder.
            surface.Save(force: false, saveTextures: false, vt: false);
            surface.Unload();
            return surface;
        }

        /// <summary>Takes away the colour that is worn off.</summary>
        private static void Wear(Texture2D picture, PaintWear paint, float2 sizeM)
        {
            Color32[] pixels = picture.GetPixels32();
            int columns = picture.width, rows = picture.height;
            float2 pixel = sizeM / new float2(columns, rows);
            float pixelM = math.cmax(pixel);
            Parallel.For(0, rows, row =>
            {
                for (int i = row * columns; i < (row + 1) * columns; i++)
                {
                    if (pixels[i].a == 0) continue;
                    float left = paint.PaintLeft(new float2(i - row * columns + 0.5f, row + 0.5f) * pixel, pixelM);
                    pixels[i].a = (byte)math.round(pixels[i].a * math.saturate(left));
                }
            });
            picture.SetPixels32(pixels);
        }

        private static TextureAsset Save(ILocalAssetDatabase database, string name, Texture2D picture, bool compress)
        {
            picture.name = name;
            picture.wrapMode = TextureWrapMode.Clamp;
            picture.filterMode = FilterMode.Trilinear;
            picture.anisoLevel = 16;
            picture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            if (compress) picture.Compress(highQuality: false);
            var asset = database.AddAsset<TextureAsset, Texture>(AssetDataPath.Create(name), picture);
            asset.Save();
            // Destroys the picture as well.
            asset.Unload();
            return asset;
        }

        /// <summary>Reads the part of a decal's pictures that it shows.</summary>
        private sealed class PictureReader : IDisposable
        {
            private readonly SurfaceAsset _surface;
            private readonly Bounds2 _area;
            private readonly MaterialLibrary.MaterialDescription _material;
            // With the virtual textures that only this material has; made when one is asked for.
            private Material _own;

            public PictureReader(SurfaceAsset surface, Bounds2 area)
            {
                _surface = surface;
                _area = area;
                _material = AssetDatabase.global.resources.materialLibrary.GetMaterialDescription(surface.materialTemplateHash);
            }

            /// <param name="property">Name of the picture in the material.</param>
            /// <param name="mostPixels">A larger one is made smaller, to this length of a side.</param>
            public Texture2D Read(string property, int mostPixels)
            {
                TextureAsset asset = _surface.textures[property];
                if (!asset.isDummy)
                {
                    try { return ReadBack(asset.Load(), mostPixels); }
                    finally { asset.Unload(); }
                }

                int stack = _material != null ? _material.GetStackConfigIndex(property) : -1;
                if (stack < 0) throw new InvalidOperationException($"picture {property} of '{_surface.name}' is missing");
                var shared = _surface.preProcessedTextureGuids.ElementAtOrDefault(stack * kLayersPerStack + _material.GetLayerIndexInStack(stack, property));
                if (AssetDatabase.global.TryGetAsset<VTTextureAsset>(shared, out var picture) && picture != null)
                {
                    try { return ReadBack(picture.Load(), mostPixels); }
                    finally { picture.Unload(); }
                }
                if (_own == null && _surface.hasVTSurfaceAsset) _own = _surface.vtSurfaceAsset.Load();
                if (_own == null) throw new InvalidOperationException($"picture {property} of '{_surface.name}' is missing");
                return ReadBack(_own.GetTexture(property), mostPixels);
            }

            /// <summary>Draws the part into a texture that can be read. Of a virtual texture the smaller
            /// copies for the distance under 512 pixels are missing; none of those is used, because a side
            /// is rounded up and the limits are higher.</summary>
            private Texture2D ReadBack(Texture source, int mostPixels)
            {
                if (!(source is Texture2D)) throw new NotSupportedException($"a picture of '{_surface.name}' is no plain picture");
                float2 part = _area.max - _area.min;
                // Whole blocks of four, to be compressed.
                int2 size = math.clamp((int2)math.ceil(new float2(source.width, source.height) * part * 0.25f) * 4, 4, mostPixels);
                bool isColour = GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
                RenderTexture target = RenderTexture.GetTemporary(size.x, size.y, 0, RenderTextureFormat.ARGB32,
                    isColour ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
                RenderTexture before = RenderTexture.active;
                bool wroteColour = GL.sRGBWrite;
                try
                {
                    GL.sRGBWrite = isColour;
                    Graphics.Blit(source, target, new Vector2(part.x, part.y), new Vector2(_area.min.x, _area.min.y));
                    RenderTexture.active = target;
                    var picture = new Texture2D(size.x, size.y, TextureFormat.RGBA32, mipChain: true, linear: !isColour) { hideFlags = HideFlags.HideAndDontSave };
                    picture.ReadPixels(new Rect(0f, 0f, size.x, size.y), 0, 0, recalculateMipMaps: false);
                    return picture;
                }
                finally
                {
                    RenderTexture.active = before;
                    GL.sRGBWrite = wroteColour;
                    RenderTexture.ReleaseTemporary(target);
                }
            }

            public void Dispose()
            {
                if (_own == null) return;
                // The material keeps the template's textures in the places it has none of its own for;
                // its own have the name of their place (VTSurfaceDataHandler.FillDebugMaterial).
                foreach (string property in _own.GetTexturePropertyNames())
                {
                    Texture texture = _own.GetTexture(property);
                    if (texture != null && texture.name == property) UnityEngine.Object.Destroy(texture);
                }
                _surface.vtSurfaceAsset.Unload();
                _own = null;
            }
        }
    }
}
