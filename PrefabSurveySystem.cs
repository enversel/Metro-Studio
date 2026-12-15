using System;
using Game;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// One-shot diagnostic probe: logs every building prefab whose
    /// name contains "Subway" or "Station" so the vanilla station
    /// prefab's exact name, lot size, geometry size, and sub-element
    /// counts can be read from the log instead of guessed.
    ///
    /// Temporary: remove once the station prefab is identified and
    /// real entity creation lands. Runs once, after prefabs load;
    /// retries each frame while the prefab query is still empty.
    /// </summary>
    public sealed partial class PrefabSurveySystem : GameSystemBase
    {
        private PrefabSystem _prefabSystem;
        private EntityQuery _buildingPrefabQuery;
        private bool _done;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _buildingPrefabQuery = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.ReadOnly<BuildingData>(),
                ComponentType.Exclude<Game.Common.Deleted>());
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (_done) return;
            try
            {
                using var prefabs =
                    _buildingPrefabQuery.ToEntityArray(Allocator.Temp);
                if (prefabs.Length == 0) return; // prefabs not loaded yet

                _done = true;
                Mod.log.Info("Metro Studio prefab survey begin: "
                    + prefabs.Length + " building prefabs");
                int matches = 0;
                for (var i = 0; i < prefabs.Length; i++)
                {
                    var entity = prefabs[i];
                    if (_prefabSystem == null
                        || !_prefabSystem.TryGetPrefab<PrefabBase>(
                            entity, out var prefab)
                        || prefab == null) continue;
                    var name = prefab.name;
                    if (string.IsNullOrEmpty(name)) continue;
                    if (name.IndexOf("Subway",
                            StringComparison.OrdinalIgnoreCase) < 0
                        && name.IndexOf("Station",
                            StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    matches++;
                    var building =
                        EntityManager.GetComponentData<BuildingData>(entity);
                    string geometry = "none";
                    if (EntityManager.HasComponent<ObjectGeometryData>(entity))
                    {
                        var g = EntityManager
                            .GetComponentData<ObjectGeometryData>(entity);
                        geometry = g.m_Size.ToString();
                    }
                    int subObjects =
                        EntityManager.HasBuffer<Game.Objects.SubObject>(entity)
                            ? EntityManager
                                .GetBuffer<Game.Objects.SubObject>(entity, true)
                                .Length
                            : -1;
                    int subNets =
                        EntityManager.HasBuffer<Game.Net.SubNet>(entity)
                            ? EntityManager
                                .GetBuffer<Game.Net.SubNet>(entity, true)
                                .Length
                            : -1;

                    Mod.log.Info("Metro Studio prefab survey: name=" + name
                        + " builtin=" + prefab.isBuiltin
                        + " lotSize=" + building.m_LotSize
                        + " geometrySize=" + geometry
                        + " subObjects=" + subObjects
                        + " subNets=" + subNets);
                }
                Mod.log.Info("Metro Studio prefab survey end, "
                    + matches + " matches");
            }
            catch (Exception e)
            {
                _done = true;
                Mod.log.Error(e, "Metro Studio: prefab survey failed");
            }
        }
    }
}
