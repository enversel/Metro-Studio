using System;
using Game.Prefabs;
using MetroStudio.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class StationClonePrefabSystem
    {
        // The donor is imported separately. These new clone IDs never
        // replace the IDs already present in saved cities.
        private const string TypeTwoName = "MetroExitType2_3m";
        private const string AlignedTypeTwoName = "MetroStudio Station Exit Aligned Type2";
        private const string B1TypeOneName = "MetroStudio B1 Street Access Type1";
        private const string B1TypeTwoName = "MetroStudio B1 Street Access Type2";

        private const string StockStairsName = "MetroStudio Stock Stair Access";
        private const string B1StockStairsName = "MetroStudio B1 Stock Stair Access";

        private Entity _stockStairs;
        private Entity _b1StockStairs;
        private Entity _alignedTypeTwo;
        private Entity _b1TypeOne;
        private Entity _b1TypeTwo;
        private ExitVisualLayout _typeTwoLayout;
        private ObjectSubAreaInfo _typeTwoClip;
        private int _nextSelectorCheck;
        private bool _sawInvalidTypeTwo;

        internal bool CanUseStockStairs => IsReady(_stockStairs) && IsReady(_b1StockStairs);

        internal bool CanUseTypeTwo => _typeTwoLayout.Active
            && IsReady(_alignedTypeTwo) && IsReady(_b1TypeTwo);

        internal Entity SelectedExitPrefab(ExitAssetKind kind, bool split)
        {
            if (kind == ExitAssetKind.VanillaStairs)
                return CanUseStockStairs ? (split ? _b1StockStairs : _stockStairs) : Entity.Null;
            if (kind == ExitAssetKind.Type2)
                return CanUseTypeTwo ? (split ? _b1TypeTwo : _alignedTypeTwo) : Entity.Null;
            return split
                ? (IsReady(_b1TypeOne) ? _b1TypeOne : AccessB1Root)
                : AlignedExitPrefab;
        }

        internal ExitVisualLayout SelectedExitLayout(ExitAssetKind kind, bool split)
        {
            // The original default footprint is the stock stair preview.
            if (kind == ExitAssetKind.VanillaStairs) return default;
            if (kind == ExitAssetKind.Type2)
                return CanUseTypeTwo ? _typeTwoLayout : default;
            return split && !IsReady(_b1TypeOne) ? default : TypeOneLayout;
        }

        internal ObjectSubAreaInfo SelectedExitClip(Entity prefab)
        {
            if (prefab == Entity.Null) return null;
            if (prefab == _alignedTypeTwo || prefab == _b1TypeTwo) return _typeTwoClip;
            return prefab == AlignedExitPrefab || prefab == _b1TypeOne ? TypeOneExitClip : null;
        }

        private void UpdateExitSelectorPrefabs()
        {
            if (_stockStairs != Entity.Null && _b1StockStairs != Entity.Null
                && _b1TypeOne != Entity.Null && _b1TypeTwo != Entity.Null && _alignedTypeTwo != Entity.Null)
                return;
            int frame = UnityEngine.Time.frameCount;
            if (frame < _nextSelectorCheck) return;
            _nextSelectorCheck = frame + 60;
            try
            {
                var source = FindSource(SourceName);
                if (source == null) return;
                // The stock stairs must load even without either optional custom donor.
                if (_stockStairs == Entity.Null)
                    _stockStairs = FindOrRegisterStockStairs(source, StockStairsName, stationRoot: false);
                if (_b1StockStairs == Entity.Null)
                    _b1StockStairs = FindOrRegisterStockStairs(source, B1StockStairsName, stationRoot: true);

                if (_b1TypeOne == Entity.Null && TypeOneLayout.Active)
                {
                    var donor = FindSource(TypeOneName);
                    if (donor != null)
                        _b1TypeOne = FindOrRegisterSelectedExit(source, donor,
                            B1TypeOneName, TypeOneLayout, stationRoot: true, dim: true);
                }

                var typeTwo = FindSource(TypeTwoName);
                if (typeTwo == null) return;
                if (!TryMeasureBounds(typeTwo, out var min, out var max)
                    || !ExitVisualLayout.TryCreateTypeTwo(min, max, out var layout)
                    || !TryGetTypeTwoClip(typeTwo, min, max, out var clip))
                {
                    if (!_sawInvalidTypeTwo)
                        Mod.log.Warn("[exit selector] Type2 must have compatible 3 m geometry and a single stair-mouth Clip Surface.");
                    _sawInvalidTypeTwo = true;
                    return;
                }

                _typeTwoLayout = layout;
                for (int i = 0; i < clip.m_NodePositions.Length; ++i)
                    clip.m_NodePositions[i] = layout.TransformPoint(clip.m_NodePositions[i]);
                _typeTwoClip = clip;
                if (_b1TypeTwo == Entity.Null)
                    _b1TypeTwo = FindOrRegisterSelectedExit(source, typeTwo, B1TypeTwoName,
                        layout, stationRoot: true, dim: false);
                if (_alignedTypeTwo == Entity.Null)
                    _alignedTypeTwo = FindOrRegisterSelectedExit(source, typeTwo, AlignedTypeTwoName,
                        layout, stationRoot: false, dim: false);
            }
            catch (Exception e)
            {
                if (!_sawInvalidTypeTwo) Mod.log.Warn("[exit selector] " + e.Message);
                _sawInvalidTypeTwo = true;
            }
        }

        private Entity FindOrRegisterStockStairs(BuildingPrefab source, string name, bool stationRoot)
        {
            var existing = FindExisting(name);
            if (existing != Entity.Null) return existing;
            // Keep native stair mesh, access markers and pedestrian subnet.
            // No decorative subobjects (including benches/lights), stops or rail.
            return Register(MakeExitClone(source, stationRoot, customName: name, cleanStockStairs: true));
        }

        private Entity FindOrRegisterSelectedExit(BuildingPrefab source, BuildingPrefab donor,
            string name, ExitVisualLayout layout, bool stationRoot, bool dim)
        {
            var existing = FindExisting(name);
            if (existing != Entity.Null) return existing;
            // Clone the game’s station/ramp definition, not the donor building.
            // Park services, stands, and props from a standalone asset must not
            // leak into a station. Only render slots and safe clip are imported.
            var clone = MakeExitClone(source, stationRoot, align: !stationRoot, customName: name);
            if (!TryCopyVisual(clone, donor, layout, dim))
            {
                UnityEngine.Object.Destroy(clone);
                return Entity.Null;
            }
            return Register(clone);
        }

        private static bool TryGetTypeTwoClip(BuildingPrefab donor, float3 min, float3 max,
            out ObjectSubAreaInfo clip)
        {
            clip = null;
            if (!donor.TryGet<ObjectSubAreas>(out var areas) || areas.m_SubAreas == null) return false;
            foreach (var area in areas.m_SubAreas)
            {
                if (area?.m_AreaPrefab == null || !area.m_AreaPrefab.TryGet<ClipArea>(out _)) continue;
                if (clip != null || !ExitClipFootprint.TryCopyTypeTwo(area.m_NodePositions, min, max, out var nodes))
                    return false;
                clip = new ObjectSubAreaInfo { m_AreaPrefab = area.m_AreaPrefab, m_NodePositions = nodes };
            }
            return clip != null;
        }
    }
}
