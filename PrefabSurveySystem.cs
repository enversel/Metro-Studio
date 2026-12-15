using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Game;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// One-shot diagnostic probe for the five vanilla subway-station
    /// prefabs identified by the first survey.
    ///
    /// The first probe queried the runtime child buffers
    /// (Game.Objects.SubObject / Game.Net.SubNet) on prefab entities,
    /// where they do not exist, so every count came back -1.  A prefab
    /// declares its composition in two other places, and this probe
    /// dumps both:
    ///
    ///   1. the managed authoring components on the PrefabBase
    ///      (ObjectSubObjects, ObjectSubNets, ObjectSubLanes,
    ///      ObjectSubAreas, service/upgrade components, ...), with
    ///      every public field and array element expanded by
    ///      reflection, so sub-object names, positions and rotations
    ///      and sub-net prefab/curve/node data are visible without
    ///      guessing field names in code; and
    ///   2. the prefab entity's ECS archetype plus the declaration
    ///      buffers Game.Prefabs.SubObject / SubNet / SubLane /
    ///      SubArea, again with every element field expanded.
    ///
    /// Temporary: remove once real station creation lands.  Runs once,
    /// after prefabs load; retries each frame while the prefab query
    /// is still empty.  Every line starts with
    /// "Metro Studio prefab survey" so the log can be grepped.
    /// </summary>
    public sealed partial class PrefabSurveySystem : GameSystemBase
    {
        private static readonly string[] TargetNames =
        {
            "SubwayStation01",
            "SubwayStation02",
            "SubwayStation03",
            "SubwayStationElevated01",
            "SubwayStationElevated02",
        };

        // Component / ECS type names worth calling out explicitly in a
        // summary line, so upgrade and service wiring is visible even
        // in a long dump.
        private static readonly string[] InterestingKeywords =
        {
            "Upgrade", "Service", "Transport", "Station", "Subway",
            "PublicTransport", "Passenger", "Platform", "Stop",
            "Route", "Line", "Entrance", "Access",
        };

        private const int MaxArrayElements = 256;
        private const int MaxDepth = 4;
        private const int MaxTextLength = 512;

        private PrefabSystem _prefabSystem;
        private EntityQuery _buildingPrefabQuery;
        private EntityQuery _netPrefabQuery;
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
            _netPrefabQuery = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.ReadOnly<NetData>(),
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
                Mod.log.Info("Metro Studio prefab survey begin (v2): "
                    + prefabs.Length + " building prefabs, targets="
                    + string.Join(",", TargetNames));

                var found = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < prefabs.Length; i++)
                {
                    var entity = prefabs[i];
                    if (_prefabSystem == null
                        || !_prefabSystem.TryGetPrefab<PrefabBase>(
                            entity, out var prefab)
                        || prefab == null) continue;
                    if (Array.IndexOf(TargetNames, prefab.name) < 0)
                        continue;
                    found.Add(prefab.name);
                    DumpPrefab(entity, prefab);
                }

                foreach (var target in TargetNames)
                    if (!found.Contains(target))
                        Mod.log.Info("Metro Studio prefab survey: target "
                            + target + " NOT FOUND");
                DumpNetPrefabs();
                Mod.log.Info("Metro Studio prefab survey end (v2), "
                    + found.Count + "/" + TargetNames.Length
                    + " targets found");
            }
            catch (Exception e)
            {
                _done = true;
                Mod.log.Error(e, "Metro Studio: prefab survey failed");
            }
        }

        // Track prefab names: the station-track lookup by PrefabID
        // failed in game although the survey shows the name on
        // SubwayStationElevated01's subnet, so list every net
        // prefab whose name mentions Subway/Station/Track with its
        // exact managed type and PrefabID.
        private void DumpNetPrefabs()
        {
            using var nets = _netPrefabQuery.ToEntityArray(Allocator.Temp);
            int shown = 0;
            for (int i = 0; i < nets.Length; i++)
            {
                if (_prefabSystem == null
                    || !_prefabSystem.TryGetPrefab<PrefabBase>(
                        nets[i], out var prefab)
                    || prefab == null) continue;
                var name = prefab.name ?? "";
                if (name.IndexOf("Subway", StringComparison.OrdinalIgnoreCase) < 0
                    && name.IndexOf("Station", StringComparison.OrdinalIgnoreCase) < 0
                    && name.IndexOf("Track", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                shown++;
                Mod.log.Info("Metro Studio prefab survey: netPrefab name='"
                    + name + "' type=" + prefab.GetType().FullName
                    + " prefabId=" + prefab.GetPrefabID()
                    + " builtin=" + prefab.isBuiltin
                    + " entity=" + nets[i].Index + ":" + nets[i].Version);
            }
            Mod.log.Info("Metro Studio prefab survey: netPrefabs shown="
                + shown + "/" + nets.Length);
        }

        private void DumpPrefab(Entity entity, PrefabBase prefab)
        {
            var building =
                EntityManager.GetComponentData<BuildingData>(entity);
            string geometry = "none";
            if (EntityManager.HasComponent<ObjectGeometryData>(entity))
            {
                var g = EntityManager
                    .GetComponentData<ObjectGeometryData>(entity);
                geometry = "size=" + FormatValue(g.m_Size, 0)
                    + " bounds=" + FormatValue(g.m_Bounds, 0)
                    + " flags=" + g.m_Flags;
            }

            Log(prefab.name, "header type=" + TypeChain(prefab.GetType())
                + " builtin=" + prefab.isBuiltin
                + " entity=" + entity.Index + ":" + entity.Version
                + " lotSize=" + building.m_LotSize
                + " geometry " + geometry);

            // Public fields declared on the prefab class itself
            // (excluding the component list, dumped separately).
            foreach (var field in PublicFields(prefab.GetType()))
            {
                if (field.Name == "components") continue;
                object value;
                try { value = field.GetValue(prefab); }
                catch (Exception e)
                {
                    Log(prefab.name, "prefabField " + field.Name
                        + " <unreadable: " + e.Message + ">");
                    continue;
                }
                Log(prefab.name, "prefabField " + field.Name + "="
                    + FormatValue(value, 0));
            }

            DumpManagedComponents(prefab);
            DumpArchetype(entity, prefab.name);
            DumpPrefabBuffers(entity, prefab.name);
        }

        private void DumpManagedComponents(PrefabBase prefab)
        {
            var components = prefab.components;
            Log(prefab.name, "managedComponents count="
                + (components == null ? -1 : components.Count));
            if (components == null) return;

            var interesting = new List<string>();
            for (int i = 0; i < components.Count; i++)
            {
                var component = components[i];
                if (component == null)
                {
                    Log(prefab.name, "component[" + i + "] null");
                    continue;
                }
                var type = component.GetType();
                if (IsInteresting(type.FullName))
                    interesting.Add(type.Name);
                Log(prefab.name, "component[" + i + "] "
                    + type.FullName + " " + FormatObject(component, 0));
            }
            Log(prefab.name, "interestingManagedComponents="
                + (interesting.Count == 0
                    ? "(none)"
                    : string.Join(",", interesting)));
        }

        private void DumpArchetype(Entity entity, string prefabName)
        {
            var types = EntityManager.GetChunk(entity).Archetype
                .GetComponentTypes(Allocator.Temp);
            try
            {
                var names = new List<string>(types.Length);
                var buffers = new List<string>();
                var interesting = new List<string>();
                for (int i = 0; i < types.Length; i++)
                {
                    var managed = types[i].GetManagedType();
                    var full = managed != null
                        ? managed.FullName
                        : types[i].ToString();
                    names.Add(full + (types[i].IsBuffer ? "[]" : ""));
                    if (types[i].IsBuffer) buffers.Add(full);
                    if (IsInteresting(full)) interesting.Add(full);
                }
                names.Sort(StringComparer.Ordinal);
                buffers.Sort(StringComparer.Ordinal);
                interesting.Sort(StringComparer.Ordinal);
                Log(prefabName, "ecsComponents(" + names.Count + ")="
                    + string.Join(",", names));
                Log(prefabName, "ecsBuffers(" + buffers.Count + ")="
                    + string.Join(",", buffers));
                Log(prefabName, "interestingEcsComponents="
                    + (interesting.Count == 0
                        ? "(none)"
                        : string.Join(",", interesting)));
            }
            finally
            {
                types.Dispose();
            }
        }

        private void DumpPrefabBuffers(Entity entity, string prefabName)
        {
            // Declaration buffers on the prefab entity.  These are the
            // Game.Prefabs.* types; the runtime Game.Objects/Game.Net
            // child buffers only exist on built instances.
            DumpBuffer<Game.Prefabs.SubObject>(entity, prefabName);
            DumpBuffer<Game.Prefabs.SubNet>(entity, prefabName);
            DumpBuffer<Game.Prefabs.SubLane>(entity, prefabName);
            DumpBuffer<Game.Prefabs.SubArea>(entity, prefabName);
        }

        private void DumpBuffer<T>(Entity entity, string prefabName)
            where T : unmanaged, IBufferElementData
        {
            var label = typeof(T).FullName;
            if (!EntityManager.HasBuffer<T>(entity))
            {
                Log(prefabName, "buffer " + label + " absent");
                return;
            }
            var buffer = EntityManager.GetBuffer<T>(entity, true);
            Log(prefabName, "buffer " + label + " count=" + buffer.Length);
            int shown = Math.Min(buffer.Length, MaxArrayElements);
            for (int i = 0; i < shown; i++)
                Log(prefabName, "buffer " + label + "[" + i + "] "
                    + FormatValue(buffer[i], 0));
            if (buffer.Length > shown)
                Log(prefabName, "buffer " + label + " truncated, "
                    + (buffer.Length - shown) + " more elements");
        }

        private static bool IsInteresting(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return false;
            foreach (var keyword in InterestingKeywords)
                if (fullName.IndexOf(keyword,
                        StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static string TypeChain(Type type)
        {
            var parts = new List<string>();
            for (var t = type; t != null && t != typeof(object);
                 t = t.BaseType)
                parts.Add(t.FullName);
            return string.Join(" -> ", parts);
        }

        private static List<FieldInfo> PublicFields(Type type)
        {
            var fields = new List<FieldInfo>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var t = type; t != null && t != typeof(object);
                 t = t.BaseType)
            {
                foreach (var field in t.GetFields(
                    BindingFlags.Public | BindingFlags.Instance
                    | BindingFlags.DeclaredOnly))
                {
                    if (field.IsStatic) continue;
                    if (seen.Add(field.Name)) fields.Add(field);
                }
            }
            return fields;
        }

        private string FormatObject(object value, int depth)
        {
            var fields = PublicFields(value.GetType());
            if (fields.Count == 0) return value.GetType().Name + " {}";
            var sb = new StringBuilder();
            sb.Append(value.GetType().Name).Append(" { ");
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(fields[i].Name).Append('=');
                object fieldValue;
                try { fieldValue = fields[i].GetValue(value); }
                catch (Exception e)
                {
                    sb.Append("<unreadable: ").Append(e.Message)
                      .Append('>');
                    continue;
                }
                sb.Append(FormatValue(fieldValue, depth + 1));
            }
            sb.Append(" }");
            return sb.ToString();
        }

        private string FormatValue(object value, int depth)
        {
            if (value == null) return "null";
            if (value is PrefabBase prefab)
                return "->prefab(" + prefab.name + ":"
                    + prefab.GetType().Name + ")";
            if (value is Entity entity)
                return "entity(" + entity.Index + ":" + entity.Version
                    + ResolveEntityName(entity) + ")";
            if (value is string text)
                return "\"" + Truncate(text) + "\"";
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is decimal)
                return Convert.ToString(value,
                    CultureInfo.InvariantCulture);
            if (value is UnityEngine.Object unityObject)
                return "->unityObject(" + unityObject.name + ":"
                    + type.Name + ")";
            if (depth > MaxDepth)
                return type.Name + "{" + Truncate(value.ToString()) + "}";
            if (value is IEnumerable enumerable)
            {
                var items = new List<string>();
                int count = 0;
                foreach (var item in enumerable)
                {
                    if (count < MaxArrayElements)
                        items.Add("[" + count + "]="
                            + FormatValue(item, depth + 1));
                    count++;
                }
                var suffix = count > MaxArrayElements
                    ? ", ... +" + (count - MaxArrayElements) + " more"
                    : "";
                return type.Name + "(" + count + ")[" 
                    + string.Join(", ", items) + suffix + "]";
            }
            if (depth >= MaxDepth)
                return type.Name + "{" + Truncate(value.ToString()) + "}";
            // Plain structs/classes (positions, rotations, curves,
            // sub-object/sub-net info entries): expand public fields.
            // Types without public fields fall back to ToString, which
            // covers float2/float3/quaternion/Bezier-style values.
            if (PublicFields(type).Count == 0)
                return Truncate(value.ToString());
            return FormatObject(value, depth);
        }

        private string ResolveEntityName(Entity entity)
        {
            try
            {
                if (entity == Entity.Null
                    || !EntityManager.Exists(entity))
                    return "";
                if (_prefabSystem != null
                    && _prefabSystem.TryGetPrefab<PrefabBase>(
                        entity, out var prefab)
                    && prefab != null)
                    return " prefab=" + prefab.name;
                if (EntityManager.HasComponent<PrefabRef>(entity))
                {
                    var prefabEntity = EntityManager
                        .GetComponentData<PrefabRef>(entity).m_Prefab;
                    if (_prefabSystem != null
                        && _prefabSystem.TryGetPrefab<PrefabBase>(
                            prefabEntity, out var referenced)
                        && referenced != null)
                        return " prefabRef=" + referenced.name;
                }
            }
            catch
            {
                // Name resolution is best-effort diagnostics only.
            }
            return "";
        }

        private static string Truncate(string text)
        {
            if (text == null) return "";
            text = text.Replace('\r', ' ').Replace('\n', ' ');
            return text.Length <= MaxTextLength
                ? text
                : text.Substring(0, MaxTextLength) + "...";
        }

        private static void Log(string prefabName, string message)
        {
            Mod.log.Info("Metro Studio prefab survey: " + prefabName
                + " " + message);
        }
    }
}
