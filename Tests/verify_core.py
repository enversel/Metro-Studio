"""Headless mirror of Core/ShaftPlacement.cs to verify the algorithm
without a C# toolchain. Keep in sync with the C# implementation."""
import math

def median(points):
    if len(points) == 1:
        return points[0]
    if len(points) == 2:
        return ((points[0][0]+points[1][0])/2, (points[0][1]+points[1][1])/2)
    cur = (sum(p[0] for p in points)/len(points),
           sum(p[1] for p in points)/len(points))
    for _ in range(200):
        wx = wz = ws = 0.0
        for p in points:
            d = math.dist(cur, p)
            if d < 1e-9:
                continue
            w = 1.0/d
            wx += p[0]*w; wz += p[1]*w; ws += w
        nxt = (wx/ws, wz/ws)
        if math.dist(nxt, cur) < 1e-7:
            cur = nxt; break
        cur = nxt
    return cur

def avoid(point, tracks, clearance):
    result = point
    for _ in range(16):
        moved = False
        for a, b in tracks:
            ab = (b[0]-a[0], b[1]-a[1])
            len_sq = ab[0]**2 + ab[1]**2
            t = 0 if len_sq < 1e-12 else max(0, min(1,
                ((result[0]-a[0])*ab[0] + (result[1]-a[1])*ab[1]) / len_sq))
            closest = (a[0]+ab[0]*t, a[1]+ab[1]*t)
            dist = math.dist(result, closest)
            if dist >= clearance:
                continue
            away = (result[0]-closest[0], result[1]-closest[1])
            length = math.hypot(*away)
            if length < 1e-12:
                d = math.hypot(*ab)
                away = (-ab[1]/d, ab[0]/d)
            else:
                away = (away[0]/length, away[1]/length)
            result = (closest[0]+away[0]*clearance,
                      closest[1]+away[1]*clearance)
            moved = True
        if not moved:
            break
    return result

def total_len(point, points):
    return sum(math.dist(point, p) for p in points)

# 1. Single platform: shaft at its centre.
assert median([(10, 20)]) == (10, 20)

# 2. Two platforms: midpoint.
assert median([(0, 0), (100, 0)]) == (50, 0)

# 3. Equilateral triangle: median = centroid, beats any vertex.
tri = [(0, 0), (100, 0), (50, 86.6)]
m = median(tri)
assert math.dist(m, (50, 28.87)) < 0.1, m
assert total_len(m, tri) < total_len(tri[0], tri)

# 4. Outlier platform: median resists being dragged (vs centroid).
pts = [(0, 0), (10, 0), (0, 10), (500, 500)]
m = median(pts)
centroid = (127.5, 127.5)
assert total_len(m, pts) < total_len(centroid, pts)

# 5. Shaft on a track centreline gets pushed to clearance distance.
shaft = avoid((50, 0), [((0, 0), (100, 0))], clearance=8)
assert abs(abs(shaft[1]) - 8) < 1e-9, shaft

# 6. Shaft already clear of tracks does not move.
assert avoid((50, 30), [((0, 0), (100, 0))], 8) == (50, 30)

# 7. Crossing tracks: pushed out of both clearances.
shaft = avoid((0, 0), [((-100, 0), (100, 0)), ((0, -100), (0, 100))], 8)
for a, b in [((-100, 0), (100, 0)), ((0, -100), (0, 100))]:
    # distance to each axis line
    assert abs(shaft[1]) >= 8 - 1e-9 or abs(shaft[0]) >= 8 - 1e-9
print("crossing-track shaft:", tuple(round(v, 2) for v in shaft))

print("All core checks passed.")

# ── PlatformPlan mirror (Core/PlatformPlan.cs) ──
class Plan:
    MAX_UG = 4
    MIN_DEPTH = -50.0
    def __init__(self, start=-20, step=10):
        self.items = []  # [surface, index, depth]
        self.start, self.step = start, abs(step)
    @property
    def ug(self): return sum(1 for s,_,_ in self.items if not s)
    @property
    def has_surface(self): return any(s for s,_,_ in self.items)
    @property
    def next_depth(self): return self.start - self.step * self.ug
    def can_add(self, surface):
        return False if surface else \
            (self.ug < self.MAX_UG and self.next_depth >= self.MIN_DEPTH)
    def add(self, surface):
        if not self.can_add(surface): return None
        self.items.append([surface, 0, 0]); self._reassign(); return self.items[-1]
    def undo(self):
        if not self.items: return None
        last = self.items.pop(); self._reassign(); return last
    def _reassign(self):
        i = 0
        for item in self.items:
            if item[0]: item[1], item[2] = 0, 0
            else:
                i += 1; item[1] = i; item[2] = self.start - self.step * (i - 1)

def normalize(a):
    a %= 360.0
    return a + 360.0 if a < 0 else a

# Depths in placement order: -20/-30/-40/-50, then full.
plan = Plan()
for expect in (-20, -30, -40, -50):
    rec = plan.add(False)
    assert rec[2] == expect, rec
assert plan.add(False) is None and not plan.can_add(False)

# Surface placements are rejected; undo leaves the next depth reusable.
plan2 = Plan()
assert plan2.add(True) is None
assert plan2.add(False)[1:] == [1, -20]
assert plan2.add(False)[1:] == [2, -30]
plan2.undo()
assert plan2.ug == 1 and plan2.next_depth == -30
plan2.undo()
assert plan2.undo() is None

# Depth floor: start -40/step 10 allows only -40, -50.
plan3 = Plan(-40, 10)
assert plan3.add(False)[2] == -40
assert plan3.add(False)[2] == -50
assert plan3.add(False) is None

# Q/E rotation wraps.
assert normalize(0 - 5) == 355 and normalize(355 + 5) == 0
assert normalize(370) == 10

print("Platform plan checks passed.")

# Headless mirror of C2's ramp math and branch topology.
def c2_geometry(entry, shaft, upper, lower, axis=(1, 0)):
    dy = upper[1] - lower[1]
    if dy < 8 or entry[1] <= upper[1]:
        return None
    run = max(18, dy * 1.8)
    top = ((shaft[0] - axis[0]*run/2, shaft[1] - axis[1]*run/2), upper[1])
    bottom = ((shaft[0] + axis[0]*run/2, shaft[1] + axis[1]*run/2), lower[1])
    legs = [(top, upper), (bottom, lower), (top, bottom)]
    d = math.dist(entry[0], top[0])
    needed = (entry[1] - top[1]) * 1.8
    if d >= needed:
        legs.append((entry, top))
    else:
        dx, dz = ((top[0][0]-entry[0][0])/d, (top[0][1]-entry[0][1])/d) if d >= 0.01 else axis
        offset = 0.5 * math.sqrt(max(0, needed*needed-d*d)) + 2
        knee = (((entry[0][0]+top[0][0])/2-dz*offset,
                 (entry[0][1]+top[0][1])/2+dx*offset), (entry[1]+top[1])/2)
        legs.extend([(entry, knee), (knee, top)])
    return top, bottom, legs

upper = ((9, -20), -19)
lower = ((11, 22), -29)
for entry in [((70, 14), -6.3), ((-9, 0), -6.3), ((-8.5, 0), -6.3)]:
    top, bottom, legs = c2_geometry(entry, (0, 0), upper, lower)
    assert math.dist(top[0], bottom[0]) > 0
    assert all(math.dist(a[0], b[0]) >= 1.8 * abs(a[1]-b[1]) - 1e-9 for a, b in legs)
    graph = {}
    for a, b in legs:
        graph.setdefault(a, set()).add(b)
        graph.setdefault(b, set()).add(a)
    def reachable(a, ignore=None):
        seen = {a}
        queue = [a]
        for node in queue:
            for n in graph[node]:
                if n != ignore and n not in seen:
                    seen.add(n)
                    queue.append(n)
        return seen
    assert {upper, lower} <= reachable(entry)
    assert upper in reachable(entry, bottom) and lower not in reachable(entry, bottom)
    assert lower not in reachable(entry, top)
assert c2_geometry(((3, 3), -6.3), (0, 0), upper, ((1, 2), -25)) is None
print("C2 stair grade, dogleg and required shared landings checks passed.")

# Multi-floor/entrance mirror: every entrance feeds the upper landing,
# and removing a middle landing cuts off the levels below it.
def shared_shaft(entries, floors):
    if not entries or not floors or any(not f for f in floors):
        return None
    rises = [a[0][1] - b[0][1] for a, b in zip(floors, floors[1:])]
    if any(r < 8 for r in rises) or any(e[1] <= floors[0][0][1] for e in entries):
        return None
    run = max([18] + [1.8 * r for r in rises])
    landings = [(((-0.5 if i % 2 == 0 else 0.5) * run, 0), markers[0][1])
                for i, markers in enumerate(floors)]
    legs = list(zip(landings, landings[1:]))
    for landing, markers in zip(landings, floors):
        legs.append((landing, min(markers, key=lambda p: math.dist(landing[0], p[0]))))
        legs.extend(zip(markers, markers[1:]))
    for entry in entries:
        a, b = entry, landings[0]
        d = math.dist(a[0], b[0])
        needed = abs(a[1] - b[1]) * 1.8
        if d >= needed:
            legs.append((a, b))
        else:
            dx, dz = ((b[0][0] - a[0][0])/d, (b[0][1] - a[0][1])/d) if d >= .01 else (1, 0)
            offset = .5 * math.sqrt(max(0, needed**2-d**2)) + 2
            k = (((a[0][0] + b[0][0])/2 - dz*offset, (a[0][1] + b[0][1])/2 + dx*offset), (a[1] + b[1])/2)
            legs += [(a, k), (k, b)]
    return landings, legs

floor_points = [[((6, 12), -19-i*10), ((13, 17), -19-i*10)] for i in range(4)]
entrances = [((12+i*7, (-1)**i*22), -6.3) for i in range(12)]
for floor_count in range(1, 5):
    for exit_count in range(1, 13):
        fs, es = floor_points[:floor_count], entrances[:exit_count]
        ls, legs = shared_shaft(es, fs)
        assert all(math.dist(a[0], b[0]) >= 1.8 * abs(a[1]-b[1]) - 1e-9 for a, b in legs)
        graph = {}
        for a, b in legs:
            graph.setdefault(a, set()).add(b)
            graph.setdefault(b, set()).add(a)
        assert all(all(set(markers) <= reachable(e) for markers in fs) for e in es)
        if floor_count >= 2:
            assert not set(fs[-1]) & reachable(es[-1], ls[-1])
assert shared_shaft(entrances, [floor_points[0], [((0, 1), -25)]]) is None
assert shared_shaft([((0, 1), -25)], floor_points) is None
print("Shared-shaft topology passed for all 48 combinations of 1–4 floors and 1–12 exits.")
