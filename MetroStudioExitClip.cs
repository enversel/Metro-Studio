using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        // Metro Studio emits its own building definitions, so the vanilla
        // ObjectTool does not place the donor's sub-areas for us.
        private void EmitTypeOneExitClip(ObjectSubAreaInfo clip, Entity exitPrefab, float3 origin, float angle)
        {
            if (clip == null) return;
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            if (!prefabs.TryGetEntity(clip.m_AreaPrefab, out var areaPrefab) || !EntityManager.Exists(areaPrefab)) return;
            var rotation = quaternion.RotateY(math.radians(angle));
            var definition = EntityManager.CreateEntity();
            _definitions.Add(definition);
            EntityManager.AddComponentData(definition, new CreationDefinition
            {
                m_Prefab = areaPrefab, m_RandomSeed = _groupId, m_Flags = CreationFlags.Hidden,
            });
            EntityManager.AddComponentData(definition, new OwnerDefinition
            {
                m_Prefab = exitPrefab, m_Position = origin, m_Rotation = rotation,
            });
            var nodes = EntityManager.AddBuffer<Game.Areas.Node>(definition);
            for (int i = 0; i <= clip.m_NodePositions.Length; ++i)
            {
                var world = origin + math.rotate(rotation, clip.m_NodePositions[i % clip.m_NodePositions.Length]);
                nodes.Add(new Game.Areas.Node(world, float.MinValue));
            }
            EntityManager.AddComponent<Updated>(definition);
            Mod.log.Info($"[exit clip] submitted origin={origin} vertices={clip.m_NodePositions.Length}");
        }

        private void AuditTypeOneExitClip(Entity exit, int number)
        {
            var clones = World.GetOrCreateSystemManaged<StationClonePrefabSystem>();
            var clip = clones.TypeOneExitClip;
            if (clip == null) return;
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            if (!prefabs.TryGetEntity(clip.m_AreaPrefab, out var expected)) return;
            int count = 0;
            if (EntityManager.HasBuffer<Game.Areas.SubArea>(exit))
                foreach (var record in EntityManager.GetBuffer<Game.Areas.SubArea>(exit, true))
                {
                    var area = record.m_Area;
                    if (area == Entity.Null || !EntityManager.Exists(area)
                        || EntityManager.HasComponent<Deleted>(area)
                        || EntityManager.HasComponent<Temp>(area)
                        || !EntityManager.HasComponent<PrefabRef>(area)
                        || !EntityManager.HasComponent<Owner>(area)) continue;
                    if (EntityManager.GetComponentData<PrefabRef>(area).m_Prefab == expected
                        && EntityManager.GetComponentData<Owner>(area).m_Owner == exit) ++count;
                }
            Mod.log.Info($"[exit clip] group={_groupId} exit={number} ownedClips={count}");
        }
    }
}
