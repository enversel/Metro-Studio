using System;
using Game.Common;
using Game.Tools;
using Unity.Entities;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private static bool IsSplitB1PlatformPlan()
        {
            var platforms = BuilderState.Plan.Platforms;
            return platforms.Count == 1 && !platforms[0].Surface
                && Math.Abs(platforms[0].Depth - UndergroundTrackDepth) <= 0.01;
        }

        private static bool IsSplitB1Layout()
            => IsSplitB1PlatformPlan() && BuilderState.Exits.Count == 1;

        private void ObserveSharedPart(int index, Entity e)
        {
            if (!SharedStation || index < 0) return;
            if (index == StreetIndex) _splitB1Root = e;
            else if (index < StreetIndex) _splitPlatforms[index] = e;
        }

        private bool HasNativeSplitOwner(Entity platform, Entity root)
            => platform != Entity.Null && root != Entity.Null
                && EntityManager.Exists(platform) && EntityManager.Exists(root)
                && EntityManager.HasComponent<Owner>(platform)
                && EntityManager.GetComponentData<Owner>(platform).m_Owner == root
                && EntityManager.HasComponent<Game.Buildings.ServiceUpgrade>(platform);

        private bool ValidateSplitB1Preview()
        {
            bool ownerOk = true;
            for (int i = 0; i < StreetIndex; i++)
                ownerOk &= HasNativeSplitOwner(_splitPlatforms[i], _splitB1Root);
            bool roadOk = _splitB1Root != Entity.Null && EntityManager.Exists(_splitB1Root)
                && EntityManager.HasComponent<Game.Buildings.Building>(_splitB1Root)
                && EntityManager.GetComponentData<Game.Buildings.Building>(_splitB1Root).m_RoadEdge == _probeRoad;
            Mod.log.Info($"Metro Studio [{SharedLogLabel}] preview group={_groupId} "
                + $"owner={ownerOk} road={roadOk}.");
            return ownerOk && roadOk;
        }

        private void AbortSplitB1Preview()
        {
            foreach (var def in _definitions)
                if (EntityManager.Exists(def)) EntityManager.DestroyEntity(def);
            _definitions.Clear();
            _buildStep = BuildStep.Idle;
            applyMode = ApplyMode.Clear;
            BuilderState.Building = false;
            BuilderState.BuildDone = false;
            BuilderState.BuildStatus = "splitB1Preview";
            Mod.log.Warn($"Metro Studio [{SharedLogLabel}] owner/road checks or game placement validation failed; discarded before Apply.");
        }

        private string SharedLogLabel => _shaftC2 ? "shaft C2" : "split B1";

        private bool AuditSplitB1AfterApply()
        {
            bool complete = true;
            for (int floor = 0; floor < StreetIndex; floor++)
            {
                var platform = _splitPlatforms[floor];
                bool ownerOk = HasNativeSplitOwner(platform, _splitB1Root)
                    && !EntityManager.HasComponent<Temp>(platform)
                    && !EntityManager.HasComponent<Temp>(_splitB1Root)
                    && !EntityManager.HasComponent<Deleted>(platform)
                    && !EntityManager.HasComponent<Deleted>(_splitB1Root);
                bool registered = false;
                if (ownerOk && EntityManager.HasBuffer<Game.Buildings.InstalledUpgrade>(_splitB1Root))
                {
                    var upgrades = EntityManager.GetBuffer<Game.Buildings.InstalledUpgrade>(_splitB1Root, true);
                    for (int i = 0; i < upgrades.Length; i++)
                        registered |= upgrades[i].m_Upgrade == platform;
                }
                Mod.log.Info($"Metro Studio [{SharedLogLabel}] post-apply group={_groupId} "
                    + $"floor={floor + 1} owner={ownerOk} installedUpgrade={registered}.");
                if (ownerOk)
                    World.GetOrCreateSystemManaged<RoadAccessAuditSystem>()
                        .CheckSplitAfterApply(_splitB1Root, platform, _groupId, _shaftC2 ? floor + 1 : 0);
                complete &= ownerOk && registered;
            }
            return complete;
        }
    }
}
