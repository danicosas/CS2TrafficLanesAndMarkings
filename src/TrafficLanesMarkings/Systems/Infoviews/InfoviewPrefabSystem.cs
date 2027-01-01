using System;
using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    /// <summary>TLM's own views in the game's info view list.</summary>
    public enum InfoviewKind
    {
        None,
        Parking,
        TransitAccess,
    }

    /// <summary>The rows of the Parking view's legend, top down.</summary>
    public enum ParkingRow : byte
    {
        Roads,
        Buildings,
        Banned,
    }

    /// <summary>A legend row with colours from one end to the other. It carries none of the game's
    /// own info mode data, so the game's colour systems leave it alone and
    /// <see cref="InfoviewColorSystem"/> does the colouring.</summary>
    public sealed class TLMGradientInfomodePrefab : GradientInfomodeBasePrefab
    {
        /// <summary>The word behind the row that says what is coloured, by the game's own text.</summary>
        public string m_ColoredKey;

        public override string infomodeTypeLocaleKey => m_ColoredKey;
    }

    /// <summary>A legend row with one colour, otherwise as <see cref="TLMGradientInfomodePrefab"/>.</summary>
    public sealed class TLMColorInfomodePrefab : ColorInfomodeBasePrefab
    {
        /// <summary>See <see cref="TLMGradientInfomodePrefab.m_ColoredKey"/>.</summary>
        public string m_ColoredKey;

        public override string infomodeTypeLocaleKey => m_ColoredKey;
    }

    /// <summary>
    /// Adds the views "Parking" and "Transit access" to the game's info view list: two prefabs of the
    /// game's own kind with their legend rows, as the mods Vehicle Use and Building Use add theirs. The
    /// list, the window, the legend with its switches and the grey city behind it are then the game's.
    /// The names and hints are in LocaleEN, under the ids the game's window looks up.
    ///
    /// Runs once per session, first in the first PrefabUpdate, before the game's systems that
    /// initialize new prefabs and fill in the rows of a view (InfoviewInitializeSystem).
    /// </summary>
    public partial class InfoviewPrefabSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // The names are the ids of the texts.
        public const string kParking = "TLMParking";
        public const string kParkingRoads = "TLMParkingRoads";
        public const string kParkingBuildings = "TLMParkingBuildings";
        public const string kParkingBanned = "TLMParkingBanned";
        public const string kParkingFree = "TLMParkingFree";
        public const string kParkingFull = "TLMParkingFull";
        public const string kTransit = "TLMTransitAccess";

        /// <summary>The longest walk of each row of the Transit access view but the last, in metres.
        /// The last row is for everything farther away or without a way to walk.</summary>
        public static readonly int[] kWalkLimitsM = { 200, 400, 600, 800 };

        // The game's words for what a row colours (NetStatusInfomodePrefab, BuildingStatusInfomodePrefab).
        private const string kColorsRoads = "NetworkColor";
        private const string kColorsBuildings = "BuildingColor";

        // Made by webpack from src/assets, imported in index.tsx.
        private const string kIconFolder = "coui://ui-mods/images/";

        private static readonly Color kGood = new Color(0.20f, 0.62f, 0.24f);
        private static readonly Color kMiddle = new Color(0.90f, 0.76f, 0.16f);
        private static readonly Color kBad = new Color(0.80f, 0.16f, 0.12f);
        private static readonly Color kBanned = new Color(0.40f, 0.16f, 0.58f);
        private static readonly Color[] kWalkColors =
        {
            kGood,
            new Color(0.56f, 0.74f, 0.22f),
            kMiddle,
            new Color(0.90f, 0.46f, 0.12f),
            kBad,
        };

        private PrefabSystem _prefabSystem;
        private ToolSystem _toolSystem;
        private InfoviewInitializeSystem _infoviews;
        private InfoviewPrefab _parking;
        private InfoviewPrefab _transit;

        /// <summary>The name of a row of the Transit access view.</summary>
        public static string WalkRowName(int row) => kTransit + row;

        /// <summary>The view of TLM's the player has open.</summary>
        public InfoviewKind Active
        {
            get
            {
                InfoviewPrefab active = _toolSystem.activeInfoview;
                if (active == null) return InfoviewKind.None;
                if (active == _parking) return InfoviewKind.Parking;
                return active == _transit ? InfoviewKind.TransitAccess : InfoviewKind.None;
            }
        }

        /// <summary>The colour number the game gave each row of the view that is open, 0 for a row the
        /// player switched off in the legend. Main thread.</summary>
        public FixedList32Bytes<byte> GetColorIndices(InfoviewKind kind)
        {
            var indices = new FixedList32Bytes<byte>();
            InfomodeInfo[] rows = (kind == InfoviewKind.Parking ? _parking : _transit).m_Infomodes;
            foreach (InfomodeInfo row in rows)
            {
                bool on = _prefabSystem.TryGetEntity(row.m_Mode, out Entity entity) && EntityManager.HasComponent<InfomodeActive>(entity);
                indices.Add(on ? (byte)EntityManager.GetComponentData<InfomodeActive>(entity).m_Index : (byte)0);
            }
            return indices;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _infoviews = World.GetOrCreateSystemManaged<InfoviewInitializeSystem>();
            RequireForUpdate(GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<InfoviewData>()));
        }

        protected override void OnUpdate()
        {
            Enabled = false;
            try
            {
                int group = FreeGroup();
                _parking = AddView(kParking, "infoview-parking.svg", group, 1, new InfomodePrefab[]
                {
                    Gradient(kParkingRoads, kColorsRoads),
                    Gradient(kParkingBuildings, kColorsBuildings),
                    Plain(kParkingBanned, kColorsRoads, kBanned),
                });
                var walks = new InfomodePrefab[kWalkColors.Length];
                for (int i = 0; i < walks.Length; i++) walks[i] = Plain(WalkRowName(i), kColorsBuildings, kWalkColors[i]);
                _transit = AddView(kTransit, "infoview-transit-access.svg", group, 2, walks);
            }
            catch (Exception e)
            {
                log.Error(e, "InfoviewPrefabSystem failed, the info views Parking and Transit access are missing");
            }
        }

        /// <summary>A group number no other view has, so TLM's two stand together in the list.</summary>
        private int FreeGroup()
        {
            var taken = new HashSet<int>();
            foreach (InfoviewPrefab view in _infoviews.infoviews) taken.Add(view.m_Group);
            int group = 1;
            while (taken.Contains(group)) group++;
            return group;
        }

        private InfoviewPrefab AddView(string name, string icon, int group, int place, InfomodePrefab[] rows)
        {
            var view = ScriptableObject.CreateInstance<InfoviewPrefab>();
            view.name = name;
            view.m_IconPath = kIconFolder + icon;
            view.m_Group = group;
            view.m_Priority = place;
            view.m_Infomodes = new InfomodeInfo[rows.Length];
            for (int i = 0; i < rows.Length; i++) view.m_Infomodes[i] = new InfomodeInfo { m_Mode = rows[i], m_Priority = i + 1 };
            // The rows come along as what the view depends on (PrefabInitializeSystem).
            _prefabSystem.AddPrefab(view);
            return view;
        }

        private static InfomodePrefab Gradient(string name, string coloredKey)
        {
            var row = ScriptableObject.CreateInstance<TLMGradientInfomodePrefab>();
            row.name = name;
            row.m_ColoredKey = coloredKey;
            row.m_Low = kGood;
            row.m_Medium = kMiddle;
            row.m_High = kBad;
            row.m_LegendType = GradientLegendType.Gradient;
            row.m_LowLabelId = kParkingFree;
            row.m_HighLabelId = kParkingFull;
            return row;
        }

        private static InfomodePrefab Plain(string name, string coloredKey, Color color)
        {
            var row = ScriptableObject.CreateInstance<TLMColorInfomodePrefab>();
            row.name = name;
            row.m_ColoredKey = coloredKey;
            row.m_Color = color;
            return row;
        }
    }
}
