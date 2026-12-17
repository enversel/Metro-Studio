"""Run the production ramp and side-link methods against small stand-ins.
Requires a .NET 8 SDK. No game references, deployment or save access.
"""
from pathlib import Path
import subprocess
import tempfile

repo = Path(__file__).resolve().parents[1]


def method(filename, signature):
    src = (repo / filename).read_text(encoding="utf-8")
    start = src.index("        private " + signature)
    return src[start:src.index("\n        }", start) + len("\n        }")]


# Keep stubs out of the SDK mod project's recursive *.cs compile items.
fixture = r"""
using System;
using System.Collections.Generic;
using MetroStudio.Core;

record struct Entity(int Index) { public static Entity Null => default; }
record struct PathNode(int Owner, int Index, float Curve = 0) {
    public int GetOwnerIndex() => Owner;
    public bool EqualsIgnoreCurvePos(PathNode p) => p.Owner == Owner && p.Index == Index;
}
record struct float2(float x, float y) {
    public float2(float v) : this(v, v) {}
    public static float2 operator +(float2 a, float2 b) => new(a.x+b.x, a.y+b.y);
}
struct CoursePos { public int m_ParentMesh; public float2 m_Elevation; }
record struct EdgeLane(float2 m_EdgeDelta);
record struct Lane(PathNode m_StartNode, PathNode m_MiddleNode, PathNode m_EndNode);
record struct SubLane(Entity m_SubLane);
enum PedestrianLaneFlags { SideConnection = 16 }
record struct PedestrianLane(PedestrianLaneFlags m_Flags);
class Fixture {
    Fixture EntityManager => this;
    Dictionary<(Entity, Type), object> data = new();
    void Set<T>(Entity e, T item) => data[(e, typeof(T))] = item;
    bool HasComponent<T>(Entity e) => data.ContainsKey((e, typeof(T)));
    T GetComponentData<T>(Entity e) => (T)data[(e, typeof(T))];
    bool HasBuffer<T>(Entity e) => HasComponent<T[]>(e);
    T[] GetBuffer<T>(Entity e, bool readOnly) => GetComponentData<T[]>(e);
    bool IsLiveLane(Entity e) => HasComponent<Lane>(e) && e != stale;
    Entity OwnerOf(Entity lane) => GetComponentData<Entity>(lane);
    Entity stale;
    static void Check(bool ok) { if (!ok) throw new Exception("exit surface mismatch"); }

    // Production methods inserted here.
    static void Main() {
        var exits = new ExitPlan();
        var a = exits.TryAdd(1566.396, 365.6432, 280.3051, 35, 10);
        var b = exits.TryAdd(1652.535, 281.2959, 285.2012, 120, 10);
        Check(b.Number == 2 && b.GroundY == 285.2012 && b.X == 1652.535
            && b.Z == 281.2959 && b.AngleDeg == 120);
        foreach (float dy in new[] { (float)(b.GroundY - a.GroundY), -5f, 0f }) {
            var mouth = new CoursePos { m_ParentMesh = -1, m_Elevation = new(0, 0.1f) };
            var bottom = new CoursePos { m_ParentMesh = 0, m_Elevation = new(-6.3f) };
            RebaseRamp(ref mouth, dy);
            RebaseRamp(ref bottom, dy);
            Check(mouth.m_Elevation == new float2(0, 0.1f));
            Check(bottom.m_Elevation == new float2(-6.3f + dy));
        }
        Check(SurfaceLinkPolicy.Fits(0, 0));
        Check(SurfaceLinkPolicy.Fits(6, -1.25f));
        Check(!SurfaceLinkPolicy.Fits(6.1f, 0));
        Check(!SurfaceLinkPolicy.Fits(3, 4.8961f));
        Check(!SurfaceLinkPolicy.Fits(float.NaN, 0));
        Check(SurfaceLinkPolicy.SameRoadSide(3, 4));
        Check(SurfaceLinkPolicy.SameRoadSide(-3, -2.5f));
        Check(!SurfaceLinkPolicy.SameRoadSide(3, -4));
        Check(!SurfaceLinkPolicy.SameRoadSide(3, 1));
        Check(!SurfaceLinkPolicy.SameRoadSide(0, 4));
        new Fixture().TestLinks();
        Check(!DirectUtilityGeometry.RequiresTap(true, false));  // Untouched vanilla control
        Check(!DirectUtilityGeometry.RequiresTap(false, true));  // Legacy one-floor/one-exit layout
        Check(DirectUtilityGeometry.RequiresTap(false, false));  // Any independent shaft requires a tap
        Check(!DirectUtilityGeometry.FitsReach(23.99f));
        Check(DirectUtilityGeometry.FitsReach(24f));
        Check(DirectUtilityGeometry.FitsReach(180f));
        Check(!DirectUtilityGeometry.FitsReach(180.01f));
        Check(!DirectUtilityGeometry.FitsReach(float.NaN));
        Check(DirectUtilityGeometry.NearCorePort(63.9f));
        Check(!DirectUtilityGeometry.NearCorePort(64.1f));
        Check(!DirectUtilityGeometry.SafeCorePortCover(-1.1f));
        Check(DirectUtilityGeometry.RequiredCover(1f, 120f, 0f, 0f, 0f) == 0f);
        Check(DirectUtilityGeometry.RequiredCover(0.97f, 117f, 0f, 3f, 0f) == 1f);
        Check(DirectUtilityGeometry.RequiredCover(0.90f, 108f, 0f, 12f, 0f) == 2f);
        Check(DirectUtilityGeometry.RequiredCover(0.1f, 2f, 0.5f) < -0.3f);
        Check(DirectUtilityGeometry.RequiredCover(0.15f, 8f, 0.5f) == -0.05f);
        Check(DirectUtilityGeometry.RequiredCover(0.5f, 50f, 0.5f) == 2f);
        Check(DirectUtilityGeometry.RequiredControlDrop(0.5f, -1f) == 0f);
        Check(Math.Abs(DirectUtilityGeometry.RequiredControlDrop(0.5f, 1.48f) - 2f) < 1e-5f);
        Check(float.IsPositiveInfinity(DirectUtilityGeometry.RequiredControlDrop(1f, 0.1f)));
        Check(DirectUtilityGeometry.RequiredControlDrop(0.5f, 7f) > DirectUtilityGeometry.MaxControlDrop);
        Check(DirectUtilityGeometry.PipeDepth < DirectUtilityGeometry.PowerDepth);
        // r5 reported a surface electric socket 130.6 m from the tap,
        // and rejected the original shallow approach on otherwise flat terrain.
        float observedReach = MathF.Sqrt(100.259f * 100.259f + 83.639f * 83.639f);
        Check(FlatIntakeDrop(observedReach, 0.27f, 0f, 0.63f) > DirectUtilityGeometry.MaxControlDrop);
        foreach (float reach in new[] { 24f, observedReach, 180f }) {
            float end = DirectUtilityGeometry.LastControlFraction(reach, 0f);
            Check(Math.Abs(reach * (1f - end) - 6f) < 0.001f);
            Check(FlatIntakeDrop(reach, 0.27f, 0f, end) <= DirectUtilityGeometry.MaxControlDrop);
            Check(DirectUtilityGeometry.LastControlFraction(reach, 8f) == 0.63f);
        }
        Console.WriteLine("Free placement, ramp elevations, side links and direct intake geometry fixtures passed.");
    }

    static float FlatIntakeDrop(float reach, float tap, float port, float endControl) {
        int steps = Math.Max(16, (int)Math.Ceiling(reach));
        float drop = 0f;
        for (int i = 1; i <= steps; i++) {
            float t = (float)i / steps;
            float u = 1f - t, w1 = 3f * u * u * t, w2 = 3f * u * t * t, w3 = t * t * t;
            float x = reach * (w1 * 0.22f + w2 * endControl + w3);
            float y = u * u * u * tap + (w1 + w2) * Math.Min(tap - 5f, port) + w3 * port;
            var required = DirectUtilityGeometry.RequiredCover(t, x, tap, reach - x, -port);
            drop = Math.Max(drop, DirectUtilityGeometry.RequiredControlDrop(t, required + y));
        }
        return drop;
    }

    void TestLinks() {
        Entity ramp = new(1), edge = new(2), src = new(3), side = new(4), walk = new(5);
        Set(ramp, new[] { new SubLane(src) });
        Set(edge, new[] { new SubLane(side), new SubLane(walk) });
        Set(src, ramp); Set(side, edge); Set(walk, edge);
        Set(src, new PedestrianLane(0)); Set(walk, new PedestrianLane(0));
        Set(side, new PedestrianLane(PedestrianLaneFlags.SideConnection));
        PathNode mouth = new(1, 5), bottom = new(1, 6), mid = new(2, 7);
        Set(src, new Lane(bottom, default, mouth));
        Set(src, new EdgeLane(new(1, 0))); // reversed ramp lane
        Set(walk, new Lane(default, mid, default));
        Set(side, new Lane(mid with { Curve = 0.7f }, default, mouth));
        Check(FindSideLink(ramp, edge, true) == (src, side, walk));
        Check(FindSideLink(ramp, edge, false).Side == Entity.Null);
        Set(side, new Lane(mouth, default, mid));
        Check(FindSideLink(ramp, edge, true).Side == side);
        stale = walk;
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
        stale = default;
        Set(side, new Lane(mouth, default, new(2, 8)));
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
        Set(side, new Lane(new(9, 5), default, mid));
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
        Set(edge, new[] { new SubLane(walk) });
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
    }
}
"""
methods = method("MetroStudioBuild.cs", "static void RebaseRamp(") + "\n" + method(
    "ExitSurfaceAudit.cs", "(Entity Ramp, Entity Side, Entity Walk) FindSideLink(")
with tempfile.TemporaryDirectory() as tmp:
    work = Path(tmp)
    (work / "Test.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>
<NuGetAudit>false</NuGetAudit><NoWarn>CS8981</NoWarn></PropertyGroup></Project>""")
    for src in (repo / "Core").glob("*.cs"):
        (work / src.name).write_bytes(src.read_bytes())
    (work / "Fixture.cs").write_text(fixture.replace("// Production methods inserted here.", methods))
    subprocess.run(["dotnet", "run", "--project", "Test.csproj"], cwd=work, check=True)
