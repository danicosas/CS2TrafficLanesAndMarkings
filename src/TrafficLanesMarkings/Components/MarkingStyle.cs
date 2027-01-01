using TrafficLanesMarkings.Systems.Prefabs;
namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// Line style, saved as an int in <see cref="MarkingLine.style"/> and
    /// <see cref="MarkingSegment.style"/>. Values are append-only: reusing or reordering one
    /// changes the lines in existing saves.
    ///
    /// Adding a style:
    ///   1. Append a value here.
    ///   2. Register its prefab clones (one per theme, EU and NA) in
    ///      <see cref="EdgeLineCloneSystem"/>; emission finds them through
    ///      <see cref="EdgeLineCloneSystem.GetCloneEntity"/>.
    ///   3. Its settings and what they are by themselves in <see cref="Utilities.LineLooks"/>, by
    ///      which a line with a colour, width or settings of its own is drawn.
    ///   4. UI: STYLE_VALUES and STYLE_KEYS in tlm-panel.tsx, the i18n strings and a
    ///      preview in stylePreviews.tsx.
    ///
    /// Emission draws unknown values as <see cref="Solid"/>, so a save made with a newer version
    /// of the mod still loads.
    /// </summary>
    public enum MarkingStyle : int
    {
        Solid = 0,
        Dashed = 1,
        // The G87 styles draw TLM's own meshes (LineMeshSystem): 10 cm wide paint in white, yellow
        // and blue. The names say where these looks came from before.
        G87Solid = 2,
        G87Dashed = 3,
        DoubleSolid = 4,
        DashedDense = 5,
        G87Yellow = 6,
        G87YellowDashed = 7,
        DashedLong = 8,
        // TLM's own curb mesh (LineMeshSystem).
        Curb = 9,
        // YellowDashed uses the '- Long' mesh: vanilla has no normal-length yellow dashed line.
        // YellowSolidDashed is the US passing-zone center line (solid on one side, dashed on the
        // other).
        YellowSolid = 10,
        YellowDashed = 11,
        YellowDoubleSolid = 12,
        YellowSolidDashed = 13,
        // The game's thick white mesh, the one the "Edge line style" option offers.
        WhiteSolidThick = 14,
        // Blue, the meshes the parking line options offer too.
        G87BlueSolid = 15,
        G87BlueDashed = 16,
        // Clones of the game's own stop line and yield line (the crossing markings it puts
        // across a lane at a stop sign, traffic lights or a yield sign). EdgeLineCloneSystem
        // finds them by what they are hosted for, not by name.
        StopLine = 17,
        SharkTeeth = 18,
        // The first game's Intersection Marking Tool's other line styles, drawn by LineLookMesh.
        SolidDashed = 19,
        DoubleDashed = 20,
        // Two dashed lines whose dashes differ in length.
        UnevenDashed = 21,
        ZigZag = 22,
        // A raised strip, no paint.
        Pavement = 23,
        // Objects along the line, which the player picks (MarkingLineLook.modelName): no prefab clones,
        // LineObjectSystem puts them up.
        Props = 24,
        Trees = 25,
        Decals = 26,
        // A fence, a guardrail or another lane with a mesh that follows the line.
        Network = 27,
    }

    public static class MarkingStyleExtensions
    {
        /// <summary>Objects stand along the line instead of paint.</summary>
        public static bool IsObjects(this MarkingStyle style) => style >= MarkingStyle.Props && style <= MarkingStyle.Network;

        /// <summary>
        /// Number of overlapping copies drawn for a style. The G87 styles keep the three copies
        /// they were always drawn with, so that lines in existing cities look the same: a single
        /// copy looked noticeably dimmer than the same mesh in parking markings, which vanilla
        /// draws once from each neighbouring lane. All other styles need one.
        /// </summary>
        public static int DrawPasses(this MarkingStyle style) => style switch
        {
            MarkingStyle.G87Solid => 3,
            MarkingStyle.G87Dashed => 3,
            MarkingStyle.G87Yellow => 3,
            MarkingStyle.G87YellowDashed => 3,
            MarkingStyle.G87BlueSolid => 3,
            MarkingStyle.G87BlueDashed => 3,
            _ => 1,
        };
    }
}
