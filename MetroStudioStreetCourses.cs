using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private readonly Dictionary<int, (float3 Mouth, float3 Street)> _streetPreview
            = new Dictionary<int, (float3, float3)>();
        private readonly Dictionary<int, (Entity Street, NetCourse Course)> _streetCourses
            = new Dictionary<int, (Entity, NetCourse)>();

        // Bound the work to one read-only sidewalk search per additional exit.
        // Run on Next, not each frame while the exit is being rotated.
        internal void PlanStreetCourses()
        {
            _streetPreview.Clear();
            if (Mod.Settings?.VanillaB1Probe == true) return;
            foreach (var exit in BuilderState.Exits.Exits)
            {

                var mouth = LocalToWorld(exit.X, exit.Z, exit.AngleDeg, 1.8f, (float)exit.GroundY, 0f);
                if (TryStreetCourse(mouth, out _, out var sidewalk))
                    _streetPreview[exit.Number] = (mouth, sidewalk);
            }
        }

        internal bool TryGetStreetPreview(int number, out (float3 Mouth, float3 Street) course)
            => _streetPreview.TryGetValue(number, out course);

        private bool TryStreetCourse(float3 mouth, out Entity street, out float3 sidewalk)
        {
            _snap ??= new RoadSnap(EntityManager, World);
            return _snap.TryFindPublicWalk(mouth, out street, out sidewalk, ClearApproach);
        }

        private bool ClearApproach(float3 mouth, float3 sidewalk)
        {
            float run = math.distance(mouth.xz, sidewalk.xz);
            if (!Core.SurfaceLinkPolicy.FitsCourse(run, sidewalk.y - mouth.y))
                return false;
            // Avoid jumping across a ditch or into a retaining wall.
            int steps = math.max(4, (int)math.ceil(run));
            for (int i = 0; i <= steps; i++)
            {
                var p = math.lerp(mouth, sidewalk, (float)i / steps);
                if (!TrySampleTerrainY(p.x, p.z, out var ground) || !math.isfinite(ground) || math.abs(p.y - ground) > 0.65f)
                    return false;
            }
            return true;
        }

        // Public courses share exact world endpoints but never a station
        // OwnerDefinition. Unbind mesh-relative heights before submitting them.
        private void PrepareIndependentWalk(List<OwnedStationCourse> courses)
        {
            var heights = new Dictionary<float3, float>();
            for (int i = 0; i < courses.Count; i++)
            {
                var segment = courses[i];
                segment.Owner = default;
                GroundRefer(ref segment.Course.m_StartPosition);
                GroundRefer(ref segment.Course.m_EndPosition);
                courses[i] = segment;
            }

            void GroundRefer(ref CoursePos pos)
            {
                var p = pos.m_Position;
                if (!heights.TryGetValue(p, out float relative))
                {
                    if (!TrySampleTerrainY(p.x, p.z, out float terrain))
                        throw new System.InvalidOperationException("Cannot sample ground for an independent walk node.");
                    relative = p.y - terrain;
                    heights.Add(p, relative);
                }
                pos.m_Entity = Entity.Null;
                pos.m_ParentMesh = -1;
                pos.m_Elevation = new float2(relative);
            }
        }

        private void AppendStreetCourses(List<OwnedStationCourse> courses)
        {
            for (int i = 0; i < _exitRamps.Count; i++)
            {
                string tag = $"Metro Studio [exit course] exit={i + 1}";
                var ramp = _exitRamps[i];
                if (!EntityManager.HasComponent<LocalConnectData>(ramp.Prefab))
                {
                    Mod.log.Warn($"{tag} skipped: pedestrian prefab has no native local connection.");
                    continue;
                }
                var a = ramp.Course.m_StartPosition;
                var b = ramp.Course.m_EndPosition;
                var rampMouth = a.m_Position.y > b.m_Position.y ? a : b;
                if (rampMouth.m_ParentMesh >= 0 || !TryStreetCourse(rampMouth.m_Position, out var street, out var sidewalk))
                {
                    Mod.log.Info($"{tag} skipped: no suitable same-side ground course from exact ramp endpoint.");
                    continue;
                }

                // Reuse the authored endpoint exactly; all public node heights
                // are normalized to local terrain together before Apply. The far end is for
                // the native sidewalk LocalConnect pass, not a forced road split.
                var mouth = rampMouth.m_Position;
                var d = sidewalk - mouth;
                var start = rampMouth;
                start.m_Flags = CoursePosFlags.IsFirst;
                start.m_CourseDelta = 0f;
                start.m_Rotation = Game.Net.NetUtils.GetNodeRotation(d);
                var end = CourseEnd(sidewalk, d, 1f, CoursePosFlags.IsLast);
                var course = new NetCourse
                {
                    m_Curve = new Bezier4x3(mouth, mouth + d / 3f, sidewalk - d / 3f, sidewalk),
                    m_Length = math.length(d),
                    m_FixedIndex = -1,
                    m_StartPosition = start,
                    m_EndPosition = end,
                };
                courses.Add(new OwnedStationCourse { Prefab = ramp.Prefab, Owner = ramp.Owner, Course = course });
                _streetCourses[i + 1] = (street, course);
                Mod.log.Info($"{tag} submitted expectedStreet={street.Index} mouth={mouth} sidewalk={sidewalk} run={math.length(d.xz):F2}m.");
            }
        }
    }
}
