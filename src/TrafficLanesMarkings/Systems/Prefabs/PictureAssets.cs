using System.IO;
using Colossal.AssetPipeline.Importers;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game.SceneFlow;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The pictures that ship with the mod (drawn by tools/make-line-pictures.py) and the asset
    /// database their textures live in, shared by the lines (<see cref="LineMeshSystem"/>) and the
    /// fills (<see cref="FillSurfaces"/>). The arrows on the traffic lights
    /// (<see cref="Signals.SignalArrowRenderSystem"/>) take theirs straight from the file. Main thread
    /// only.
    /// </summary>
    internal static class PictureAssets
    {
        private static readonly ILog log = Mod.log;

        // Copied next to the dll by the project file (CopyPictures).
        private const string kPictureFolder = "Pictures";

        private static ILocalAssetDatabase _database;
        private static string _folder;

        /// <summary>False, with an error in the log, when the mod's own folder is not found.</summary>
        public static bool TryOpen(out ILocalAssetDatabase database, out string folder)
        {
            if (_database == null)
            {
                if (GameManager.instance.modManager.TryGetExecutableAsset(Mod.Instance, out var mod))
                {
                    _folder = Path.Combine(Path.GetDirectoryName(mod.path), kPictureFolder);

                    // In the game's temporary folder, deleted when the game closes: the files are
                    // made anew each session, so a changed picture never meets an old file.
                    // Registered because prefabs find their assets by id through the global one.
                    ILocalAssetDatabase transient = AssetDatabase.GetTransient();
                    transient.MarkForDeletion();
                    AssetDatabase.global.RegisterDatabase(transient).GetAwaiter().GetResult();
                    _database = transient;
                }
                else
                {
                    log.Error("PictureAssets: the mod's own folder could not be found, TLM's own line and fill looks are not available");
                }
            }
            database = _database;
            folder = _folder;
            return _database != null;
        }

        /// <summary>A PNG as a texture to draw with directly, with smaller copies for the distance and
        /// without repeating. Null, with an error in the log, when it cannot be read.</summary>
        public static Texture2D LoadPicture(string picturePath)
        {
            try
            {
                byte[] file = File.ReadAllBytes(picturePath);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true)
                {
                    name = "TrafficLanesMarkings " + Path.GetFileNameWithoutExtension(picturePath),
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    // Kept while the game clears out what no scene uses.
                    hideFlags = HideFlags.HideAndDontSave,
                };
                if (ImageConversion.LoadImage(texture, file, markNonReadable: true)) return texture;
                UnityEngine.Object.Destroy(texture);
                log.Error($"PictureAssets: '{picturePath}' is not a picture");
            }
            catch (System.Exception e)
            {
                log.Error(e, $"PictureAssets: '{picturePath}' could not be read");
            }
            return null;
        }

        /// <summary>Makes a texture that repeats out of a PNG with four channels. It is written to
        /// its file and unloaded again: the game loads it from there when it is first drawn.</summary>
        /// <param name="name">Name of the texture's file, unique among TLM's assets.</param>
        /// <param name="relief">The picture holds slopes (a normal map), not colours.</param>
        public static TextureAsset ImportTexture(ILocalAssetDatabase database, string name, string picturePath, bool relief = false)
        {
            DefaultTextureImporter.ImportSettings settings;
            if (relief)
            {
                settings = Colossal.AssetPipeline.Settings.Defaults.Texture.GetNormal(TextureWrapMode.Repeat);
            }
            else
            {
                settings = DefaultTextureImporter.ImportSettings.GetDefault();
                settings.wrapMode = TextureWrapMode.Repeat;
            }
            var importer = (DefaultTextureImporter)ImporterCache.GetImporter(".png");
            using (TextureImporter.Texture picture = importer.Import(settings, picturePath))
            {
                var asset = database.AddAsset<TextureAsset, TextureImporter.ITexture>(AssetDataPath.Create(name), picture);
                asset.Save();
                asset.Unload();
                return asset;
            }
        }
    }
}
