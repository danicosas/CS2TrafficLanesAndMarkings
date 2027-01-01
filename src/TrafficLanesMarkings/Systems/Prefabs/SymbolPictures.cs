using System.Collections.Generic;
using Game.Rendering;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The pictures symbols, texts and TLM's own lane arrows are painted with: the letters A to Z,
    /// the digits, a bicycle and the arrows, drawn by tools/make-line-pictures.py. White for
    /// everything; yellow for what the player can pick a colour for, as real roads paint words and
    /// arrows in yellow too (a British bus stop, road works in much of Europe).
    /// <see cref="LineMeshSystem"/> makes a mesh of each and <see cref="SymbolCloneSystem"/> the
    /// marking prefab that is painted. Named by picture and colour, see <see cref="NameOf"/>.
    /// </summary>
    internal static class SymbolPictures
    {
        /// <summary>Width of every symbol mesh. A picture of another width scales it
        /// (<see cref="SymbolCloneSystem.ScaledTo"/>); along the road the game stretches it over the
        /// whole lane it is painted as.</summary>
        public const float kMeshWidthM = 1f;

        /// <summary>Picture and colour as one name, which the prefab names are made of. Saved with
        /// the painted lanes, so it must never change.</summary>
        public static string NameOf(string picture, RoadSymbolColour colour) => $"{colour} {picture}";

        public static string MeshName(string name) => $"TrafficLanesMarkings Symbol {name} Mesh";

        /// <summary>Every picture in every colour it comes in (<see cref="NameOf"/>).</summary>
        public static readonly string[] kNames = ListNames();

        private static string[] ListNames()
        {
            var both = new List<string>();
            for (char c = 'A'; c <= 'Z'; c++) both.Add(c.ToString());
            for (char c = '0'; c <= '9'; c++) both.Add(c.ToString());
            both.Add("Bicycle");
            var white = new List<string> { RoadSymbolLayout.MergePicture(left: true), RoadSymbolLayout.MergePicture(left: false) };
            const ArrowDirection kAll = ArrowDirection.Left | ArrowDirection.Forward | ArrowDirection.Right;
            for (var directions = ArrowDirection.None; directions <= kAll; directions++)
            {
                for (int uTurn = -1; uTurn <= 1; uTurn++)
                {
                    if (directions == ArrowDirection.None && uTurn == 0) continue;
                    // The palette has the arrows without a U-turn, but for all three ways in one,
                    // and the U-turn alone.
                    bool picked = uTurn == 0 ? directions != kAll : directions == ArrowDirection.None;
                    (picked ? both : white).Add(RoadSymbolLayout.ArrowPicture(directions, uTurn));
                }
            }
            var names = new List<string>();
            foreach (string picture in both)
            {
                names.Add(NameOf(picture, RoadSymbolColour.White));
                names.Add(NameOf(picture, RoadSymbolColour.Yellow));
            }
            foreach (string picture in white) names.Add(NameOf(picture, RoadSymbolColour.White));
            return names.ToArray();
        }

        /// <summary>The meshes for <see cref="LineMeshSystem"/>. 'DefaultDecal' lays one picture over
        /// the lane, its top where the lane ends and its right on the lane's right (the game turns
        /// the decal's box to the lane, BatchDataHelpers.BuildTransformMatrix), which a letter needs
        /// and 'CurvedDecal' is not known to do. The box is scaled in height with the width, so it
        /// starts higher than a line's to still reach the road under a narrow letter. Over the lines
        /// and fills, in their colours and shine; on bridges too, whose decks count as
        /// buildings.</summary>
        public static IEnumerable<DecalRecipe> Recipes()
        {
            foreach (string name in kNames)
            {
                yield return new DecalRecipe
                {
                    name = MeshName(name),
                    picture = $"Symbol{name.Replace(" ", "")}.png",
                    template = "DefaultDecal",
                    size = new Vector3(kMeshWidthM, 1.5f, 1f),
                    smoothness = name.StartsWith(nameof(RoadSymbolColour.Yellow)) ? 0.3f : 0.4f,
                    drawOrder = 5,
                    layers = DecalLayers.Terrain | DecalLayers.Roads | DecalLayers.Buildings,
                };
            }
        }
    }
}
