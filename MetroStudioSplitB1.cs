using System;
using Game.Common;
using Game.Tools;
using Unity.Entities;
using Unity.Collections;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        internal static bool IsSplitB1PlatformPlan()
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
            if (index < StreetIndex) _splitPlatforms[index] = e;
            else if (index < ExitEndIndex) _sharedExits[index - StreetIndex] = e;
            if (index == StationRootIndex) _splitB1Root = e;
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
            bool exitsOk = AuditSharedExitBuildings("preview");
            Mod.log.Info($"Metro Studio [{SharedLogLabel}] preview group={_groupId} "
                + $"owner={ownerOk} exits={exitsOk}.");
            return ownerOk && exitsOk;
        }

        private Entity NativeExitRoad(Entity exit)
        {
            if (exit == Entity.Null || !EntityManager.Exists(exit)
                || !EntityManager.HasComponent<Game.Buildings.Building>(exit))
                return Entity.Null;
            var road = EntityManager.GetComponentData<Game.Buildings.Building>(exit).m_RoadEdge;
            return road != Entity.Null && EntityManager.Exists(road)
                && EntityManager.HasComponent<Game.Net.Edge>(road)
                && !EntityManager.HasComponent<Deleted>(road)
                && !EntityManager.HasComponent<Temp>(road)
                ? road : Entity.Null;
        }

        // A missing road is a service/access diagnostic, not a reason
        // to move or discard a freely placed exit. Native engine errors
        // and ownership checks still gate Apply.
        private bool AuditSharedExitBuildings(string phase)
        {
            bool all = true;
            for (int i = 0; i < ExitEndIndex - StreetIndex; i++)
            {
                var exit = _sharedExits[i];
                bool present = exit != Entity.Null && EntityManager.Exists(exit)
                    && EntityManager.HasComponent<Game.Buildings.Building>(exit)
                    && !EntityManager.HasComponent<Deleted>(exit)
                    && (phase == "preview" || !EntityManager.HasComponent<Temp>(exit));
                var road = present ? NativeExitRoad(exit) : Entity.Null;
                if (present && EntityManager.HasComponent<Game.Objects.Transform>(exit))
                {
                    var expected = _expectedObjects[StreetIndex + i].Origin;
                    var actual = EntityManager.GetComponentData<Game.Objects.Transform>(exit).m_Position;
                    Mod.log.Info($"Metro Studio [exit placement] {phase} exit={i + 1} "
                        + $"expected={expected} actual={actual} deltaY={actual.y - expected.y:F3}.");
                }
                Mod.log.Info($"Metro Studio [road probe] {phase} exit={i + 1} "
                    + $"present={present} nativeRoad={road.Index}:{road.Version}.");
                all &= present;
            }
            return all;
        }

        // Read native preview results only. Never enable Anarchy or clear Error.
        private void LogPlacementErrors()
        {
            using var errors = m_ErrorQuery.ToEntityArray(Allocator.Temp);
            const string label = "[placement check]";
            Mod.log.Warn($"Metro Studio {label} group={_groupId} blockingEntities={errors.Length}.");
            int shown = 0;
            for (int i = 0; i < errors.Length && i < 20; i++)
            {
                var entity = errors[i];
                Mod.log.Warn($"Metro Studio {label} blocked={Describe(entity)}.");
                if (!EntityManager.HasBuffer<Game.Notifications.IconElement>(entity)) continue;
                var icons = EntityManager.GetBuffer<Game.Notifications.IconElement>(entity, true);
                for (int j = 0; j < icons.Length && shown < 40; j++)
                {
                    var icon = icons[j].m_Icon;
                    if (!EntityManager.HasComponent<Game.Prefabs.PrefabRef>(icon)) continue;
                    var prefab = EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(icon).m_Prefab;
                    if (!EntityManager.HasComponent<Game.Prefabs.ToolErrorData>(prefab)) continue;
                    var error = EntityManager.GetComponentData<Game.Prefabs.ToolErrorData>(prefab).m_Error;
                    var target = EntityManager.HasComponent<Target>(icon)
                        ? EntityManager.GetComponentData<Target>(icon).m_Target : Entity.Null;
                    var location = EntityManager.HasComponent<Game.Notifications.Icon>(icon)
                        ? EntityManager.GetComponentData<Game.Notifications.Icon>(icon).m_Location
                        : default;
                    Mod.log.Warn($"Metro Studio {label} error={error} subject={Describe(entity)} "
                        + $"target={Describe(target)} at={location}.");
                    shown++;
                }
            }
            if (shown == 0)
                Mod.log.Warn($"Metro Studio {label} no native error icon was readable.");

            string Describe(Entity entity)
            {
                if (entity == Entity.Null || !EntityManager.Exists(entity)) return "none";
                var prefab = EntityManager.HasComponent<Game.Prefabs.PrefabRef>(entity)
                    ? EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(entity).m_Prefab
                    : Entity.Null;
                string kind = EntityManager.HasComponent<Game.Net.Edge>(entity) ? "edge"
                    : EntityManager.HasComponent<Game.Net.Node>(entity) ? "node"
                    : EntityManager.HasComponent<Game.Buildings.Building>(entity) ? "building" : "other";
                var owner = EntityManager.HasComponent<Owner>(entity)
                    ? EntityManager.GetComponentData<Owner>(entity).m_Owner : Entity.Null;
                return $"{entity.Index}:{entity.Version}/{kind}/'{PrefabName(prefab)}'/owner={owner.Index}";
            }
        }

        private void AbortSplitB1Preview(bool gameRejected)
        {
            foreach (var def in _definitions)
                if (EntityManager.Exists(def)) EntityManager.DestroyEntity(def);
            _definitions.Clear();
            _buildStep = BuildStep.Idle;
            applyMode = ApplyMode.Clear;
            BuilderState.Building = false;
            BuilderState.BuildDone = false;
            BuilderState.BuildStatus = gameRejected ? "placementRejected" : "splitB1Preview";
            Mod.log.Warn($"Metro Studio [{SharedLogLabel}] owner/exit checks or game placement validation failed; discarded before Apply.");
        }

        private string SharedLogLabel => _shaftC2 ? "shaft C2" : "split B1";

        private bool AuditSplitB1AfterApply()
        {
            bool complete = AuditSharedExitBuildings("post-apply");
            if (_shaftC2)
            {
                bool coreLive = _splitB1Root != Entity.Null && EntityManager.Exists(_splitB1Root)
                    && EntityManager.HasComponent<Game.Buildings.Building>(_splitB1Root)
                    && !EntityManager.HasComponent<Temp>(_splitB1Root)
                    && !EntityManager.HasComponent<Deleted>(_splitB1Root);
                complete &= coreLive;
                Mod.log.Info($"Metro Studio [shaft core] group={_groupId} root={_splitB1Root.Index} "
                    + $"live={coreLive} exits={ExitEndIndex - StreetIndex} platforms={StreetIndex}.");
            }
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
