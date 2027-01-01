using System;
using System.IO;
using Colossal.PSI.Environment;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// What every new city starts from: the City settings and the defaults per road type for
    /// markings and speeds, saved from a city by the player as a <see cref="CityFile"/> with only
    /// the kinds that are not tied to a place. <see cref="CityFileSystem"/> puts it on a new city;
    /// a city that is loaded from a save is never touched. Without the file a new city starts as
    /// the mod has it.
    /// </summary>
    internal static class NewCityDefaults
    {
        /// <summary>In the mod's own folder under the game's user data path.</summary>
        public static string FilePath => Path.Combine(EnvPath.kUserDataPath, "ModsData", nameof(TrafficLanesMarkings), "NewCityDefaults" + CityFiles.kExtension);

        /// <summary>Whether there are any, as of the last look, save or clear.</summary>
        public static bool Exists { get; private set; }

        public static bool Look() => Exists = File.Exists(FilePath);

        /// <summary>Saves the loaded city's as the defaults, in place of the ones there were.
        /// False, with the system's message, when the file could not be written.</summary>
        public static bool Save(World world, out string error)
        {
            string text = CityFile.Collect(new CityFileContext(world), CityFileKinds.WholeCity, out int entries);
            return Try(() => CityFiles.Write(FilePath, text), $"{entries} settings saved", out error);
        }

        public static bool Clear(out string error) => Try(() => File.Delete(FilePath), "cleared", out error);

        private static bool Try(Action change, string done, out string error)
        {
            error = "";
            try
            {
                change();
                Mod.log.Info($"defaults for new cities: {done}, {FilePath}");
            }
            catch (Exception e) when (CityFiles.IsFileError(e))
            {
                error = e.Message;
                Mod.log.Warn($"defaults for new cities: {FilePath} could not be changed: {e.Message}");
            }
            Look();
            return error.Length == 0;
        }
    }
}
