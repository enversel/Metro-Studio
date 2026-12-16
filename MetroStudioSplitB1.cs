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

        private bool HasNativeSplitOwner(Entity platform, Entity root)
            => platform != Entity.Null && root != Entity.Null
                && EntityManager.Exists(platform) && EntityManager.Exists(root)
                && EntityManager.HasComponent<Owner>(platform)
                && EntityManager.GetComponentData<Owner>(platform).m_Owner == root
                && EntityManager.HasComponent<Game.Buildings.ServiceUpgrade>(platform);

        private bool ValidateSplitB1Preview()
        {
            bool ownerOk = HasNativeSplitOwner(_splitB1Platform, _splitB1Root);
            bool roadOk = _splitB1Root != Entity.Null && EntityManager.Exists(_splitB1Root)
                && EntityManager.HasComponent<Game.Buildings.Building>(_splitB1Root)
                && EntityManager.GetComponentData<Game.Buildings.Building>(_splitB1Root).m_RoadEdge == _probeRoad;
            Mod.log.Info($"Metro Studio [split B1] preview group={_groupId} "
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
            Mod.log.Warn("Metro Studio [split B1] owner/road checks or game placement validation failed; discarded before Apply.");
        }

        private bool AuditSplitB1AfterApply()
        {
            bool ownerOk = HasNativeSplitOwner(_splitB1Platform, _splitB1Root)
                && !EntityManager.HasComponent<Temp>(_splitB1Platform)
                && !EntityManager.HasComponent<Temp>(_splitB1Root)
                && !EntityManager.HasComponent<Deleted>(_splitB1Platform)
                && !EntityManager.HasComponent<Deleted>(_splitB1Root);
            bool registered = false;
            if (ownerOk && EntityManager.HasBuffer<Game.Buildings.InstalledUpgrade>(_splitB1Root))
            {
                var upgrades = EntityManager.GetBuffer<Game.Buildings.InstalledUpgrade>(_splitB1Root, true);
                for (int i = 0; i < upgrades.Length; i++)
                    registered |= upgrades[i].m_Upgrade == _splitB1Platform;
            }
            Mod.log.Info($"Metro Studio [split B1] post-apply group={_groupId} "
                + $"owner={ownerOk} installedUpgrade={registered}.");
            if (ownerOk)
                World.GetOrCreateSystemManaged<RoadAccessAuditSystem>()
                    .CheckSplitAfterApply(_splitB1Root, _splitB1Platform, _groupId);
            return ownerOk && registered;
        }
    }
}
