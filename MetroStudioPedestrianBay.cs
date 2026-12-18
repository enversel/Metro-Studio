using System;
using System.Collections.Generic;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using MetroStudio.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private readonly List<(float2 Min, float2 Max)> _pedestrianBayBounds = new List<(float2, float2)>();
        private const string PedestrianBaySurface = "Pavement Surface 01";

        // Optional flat-ground prototype. Keep visible pavement independent
        // from the station's already tested, native walk courses.
        private void TryEmitPedestrianBay(ObjectSubAreaInfo clip, ExitVisualLayout layout,
            Entity exitPrefab, float3 origin, float angle, int number)
        {
            if (Mod.Settings?.PedestrianBayProbe != true) return;
            string tag = $"[pedestrian bay] exit={number}";
            if (clip == null || !layout.Active)
            {
                Mod.log.Info($"{tag} skipped: aligned Type1 with authored clip required");
                return;
            }
            int startDefinitionCount = _definitions.Count;
            try
            {
                var surface = FindPrefab(PedestrianBaySurface);
                if (surface == Entity.Null || !EntityManager.HasComponent<SurfaceData>(surface)
                    || !EntityManager.HasComponent<AreaGeometryData>(surface)
                    || EntityManager.GetComponentData<AreaGeometryData>(surface).m_Type != Game.Areas.AreaType.Surface
                    || (EntityManager.GetComponentData<AreaGeometryData>(surface).m_Flags
                       & Game.Areas.GeometryFlags.ClipTerrain) != 0)
                {
                    Mod.log.Warn($"{tag} skipped: normal pavement surface unavailable");
                    return;
                }

                float minX = layout.Centre.x - layout.Length / 2f;
                float maxX = layout.Centre.x + layout.Length / 2f;
                float minZ = -layout.Width / 2f, maxZ = layout.Width / 2f;
                foreach (var p in clip.m_NodePositions)
                {
                    minX = math.min(minX, p.x);
                    maxX = math.max(maxX, p.x);
                    minZ = math.min(minZ, p.z);
                    maxZ = math.max(maxZ, p.z);
                }
                var strips = PedestrianBayPlan.Strips(new PedestrianBayPlan.Rect(minX, minZ, maxX, maxZ));
                var rotation = quaternion.RotateY(math.radians(angle));
                var nodes = new float3[4][];
                float2 lo = new float2(float.PositiveInfinity), hi = new float2(float.NegativeInfinity);
                for (int i = 0; i < strips.Length; ++i)
                {
                    var r = strips[i];
                    // Match the standard editor's clockwise surface loop.
                    nodes[i] = new[]
                    {
                        origin + math.rotate(rotation, new float3(r.MinX, 0f, r.MinZ)),
                        origin + math.rotate(rotation, new float3(r.MinX, 0f, r.MaxZ)),
                        origin + math.rotate(rotation, new float3(r.MaxX, 0f, r.MaxZ)),
                        origin + math.rotate(rotation, new float3(r.MaxX, 0f, r.MinZ)),
                    };
                    for (int k = 0; k < nodes[i].Length; ++k)
                    {
                        var p = nodes[i][k];
                        lo = math.min(lo, p.xz);
                        hi = math.max(hi, p.xz);
                    }
                    // Fail closed on sloping ground; no flattening.
                    for (int a = 0; a <= 4; ++a)
                        for (int b = 0; b <= 2; ++b)
                        {
                            var p = math.lerp(math.lerp(nodes[i][0], nodes[i][3], a / 4f),
                                math.lerp(nodes[i][1], nodes[i][2], a / 4f), b / 2f);
                            if (!TrySampleTerrainY(p.x, p.z, out var y)
                                || !math.isfinite(y) || math.abs(y - origin.y) > 0.3f)
                            {
                                Mod.log.Info($"{tag} skipped: requires level bare ground");
                                return;
                            }
                        }
                }
                foreach (var previous in _pedestrianBayBounds)
                    if (math.all(hi >= previous.Min) && math.all(lo <= previous.Max))
                    {
                        Mod.log.Info($"{tag} skipped: another exit's paving overlaps");
                        return;
                    }
                _snap ??= new RoadSnap(EntityManager, World);
                if (!_snap.IsPedestrianBayClear(lo - 0.25f, hi + 0.25f))
                {
                    Mod.log.Info($"{tag} skipped: existing surface network or building nearby");
                    return;
                }
                var owner = new OwnerDefinition { m_Prefab = exitPrefab, m_Position = origin, m_Rotation = rotation };
                foreach (var points in nodes)
                {
                    var def = EntityManager.CreateEntity();
                    _definitions.Add(def);
                    EntityManager.AddComponentData(def, new CreationDefinition
                    {
                        m_Prefab = surface, m_RandomSeed = _groupId, m_Flags = CreationFlags.Hidden,
                    });
                    EntityManager.AddComponentData(def, owner);
                    var buffer = EntityManager.AddBuffer<Game.Areas.Node>(def);
                    for (int k = 0; k <= points.Length; ++k)
                        buffer.Add(new Game.Areas.Node(points[k % points.Length], float.MinValue));
                    EntityManager.AddComponent<Updated>(def);
                }
                _pedestrianBayBounds.Add((lo, hi));
                Mod.log.Info($"{tag} submitted 4 owned pavement strips");
            }
            catch (Exception ex)
            {
                for (int i = _definitions.Count - 1; i >= startDefinitionCount; --i)
                {
                    var def = _definitions[i];
                    if (EntityManager.Exists(def)) EntityManager.DestroyEntity(def);
                    _definitions.RemoveAt(i);
                }
                Mod.log.Warn($"{tag} pavement skipped: {ex.Message}");
            }
        }

        private void AuditPedestrianBay(Entity exit, int number)
        {
            if (Mod.Settings?.PedestrianBayProbe != true
                || !EntityManager.HasBuffer<Game.Areas.SubArea>(exit)) return;
            var surface = FindPrefab(PedestrianBaySurface);
            if (surface == Entity.Null) return;
            int count = 0;
            foreach (var sub in EntityManager.GetBuffer<Game.Areas.SubArea>(exit, true))
            {
                var area = sub.m_Area;
                if (EntityManager.Exists(area)
                    && !EntityManager.HasComponent<Deleted>(area) && !EntityManager.HasComponent<Temp>(area)
                    && EntityManager.HasComponent<PrefabRef>(area)
                    && EntityManager.HasComponent<Owner>(area)
                    && EntityManager.GetComponentData<Owner>(area).m_Owner == exit
                    && EntityManager.GetComponentData<PrefabRef>(area).m_Prefab == surface) ++count;
            }
            Mod.log.Info($"[pedestrian bay] group={_groupId} exit={number} ownedPaving={count}");
        }
    }
}
